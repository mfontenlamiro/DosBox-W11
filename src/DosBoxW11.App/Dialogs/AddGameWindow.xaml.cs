using System.IO;
using System.Windows;
using System.Windows.Media;
using DosBoxW11.App.Converters;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Dialogs;

/// <summary>Confirms how a detected game is added: ready to play, or installed first.</summary>
public partial class AddGameWindow : FluentWindow
{
    private readonly ImportAnalysis _analysis;
    private readonly bool _alreadyInLibraryFolder;
    private readonly DosGameDatabase? _db;
    private readonly IdentifyResult _identity;
    private GameMatch? _match;
    private string? _coverPath;
    private bool _installFolderEdited;

    public AddGameWindow(ImportAnalysis analysis, bool alreadyInLibraryFolder, DosGameDatabase? db = null, IdentifyResult? identity = null)
    {
        InitializeComponent();
        _analysis = analysis;
        _db = db;
        _identity = identity ?? IdentifyResult.None;
        _alreadyInLibraryFolder = alreadyInLibraryFolder;
        _coverPath = analysis.CoverImage;

        SourceText.Text = analysis.SourcePath;
        SourceIcon.Symbol = analysis.Kind switch
        {
            SourceKind.CdImage => SymbolRegular.Record24,
            SourceKind.FloppyImage => SymbolRegular.Save24,
            SourceKind.Archive => SymbolRegular.FolderZip24,
            _ => SymbolRegular.Folder24,
        };
        TitleBox.Text = analysis.SuggestedTitle;
        ImportNotice.IsOpen = analysis.ImportedConfig is not null;

        // Program lists.
        var all = analysis.Candidates.Select(ExeItem.From).ToList();
        GameExeBox.ItemsSource = all;
        GameExeBox.SelectedItem = all.FirstOrDefault(i => i.Path == analysis.SuggestedGame?.RelativePath) ?? all.FirstOrDefault();

        var setups = new List<ExeItem> { ExeItem.None };
        setups.AddRange(all);
        SetupExeBox.ItemsSource = setups;
        SetupExeBox.SelectedItem = setups.FirstOrDefault(i => i.Path is not null && i.Path == analysis.SuggestedSetup?.RelativePath) ?? ExeItem.None;

        var installers = all.OrderByDescending(i => analysis.Candidates.First(c => c.RelativePath == i.Path).Role == ExecutableRole.Installer).ToList();
        InstallerBox.ItemsSource = installers;
        InstallerBox.SelectedItem = installers.FirstOrDefault(i => i.Path == analysis.SuggestedInstaller?.RelativePath) ?? installers.FirstOrDefault();

        CdRadio.IsChecked = analysis.InstallMedia == InstallMediaKind.CdRom;
        FloppyRadio.IsChecked = analysis.InstallMedia == InstallMediaKind.Floppy;
        if (analysis.Kind == SourceKind.CdImage)
        {
            FloppyRadio.IsEnabled = false;
        }
        else if (analysis.Kind == SourceKind.FloppyImage)
        {
            CdRadio.IsEnabled = false;
        }

        // Copying only makes sense for plain folders that are not already managed.
        CopyBox.Visibility = analysis.Kind == SourceKind.Folder && !alreadyInLibraryFolder ? Visibility.Visible : Visibility.Collapsed;

        // Disc and floppy images cannot be "played" in place unless a program was found on them.
        if (analysis.Kind is SourceKind.CdImage or SourceKind.FloppyImage && all.Count == 0)
        {
            ReadyRadio.IsEnabled = false;
        }

        if (analysis.NeedsInstall || !ReadyRadio.IsEnabled)
        {
            InstallRadio.IsChecked = true;
        }
        else
        {
            ReadyRadio.IsChecked = true;
        }

        NoProgramNotice.IsOpen = all.Count == 0 && analysis.Kind == SourceKind.Folder && analysis.ImportedConfig is null;

        UpdateInstallFolder();
        InstallFolderBox.TextChanged += (_, _) => _installFolderEdited = InstallFolderBox.IsKeyboardFocusWithin || _installFolderEdited;
        ShowIdentity();
        UpdateCover();
    }

    /// <summary>The database game the user confirmed, if any.</summary>
    public GameMatch? Match => _match;

    private void ShowIdentity()
    {
        if (_db is null)
        {
            return;
        }

        IdentityPanel.Visibility = Visibility.Visible;
        if (_identity.Confident is { } confident)
        {
            UseMatch(confident);
        }
        else if (_identity.Best is { Score: >= 20 } guess)
        {
            IdentityIcon.Symbol = SymbolRegular.QuestionCircle24;
            IdentityText.Text = $"Is this {guess.Title}?";
            IdentityDetail.Text = guess.Summary;
            AcceptMatchButton.Visibility = Visibility.Visible;
            ChooseMatchButton.Content = "Choose…";
        }
        else
        {
            IdentityIcon.Symbol = SymbolRegular.Search24;
            IdentityText.Text = "Game not recognised";
            IdentityDetail.Text = "Find it in the DOS game database to get its name, cover art and details.";
            AcceptMatchButton.Visibility = Visibility.Collapsed;
            ChooseMatchButton.Content = "Find game…";
        }
    }

    private void UseMatch(GameMatch match)
    {
        _match = match;
        TitleBox.Text = match.Title;
        IdentityIcon.Symbol = SymbolRegular.CheckmarkCircle24;
        IdentityText.Text = "Identified: " + match.Title;
        IdentityDetail.Text = match.Kind == MatchKind.Title ? match.Summary : $"{match.Summary}  —  {match.Reason}";
        AcceptMatchButton.Visibility = Visibility.Collapsed;
        ChooseMatchButton.Content = "Not right?";

        // The identifying file is usually the main program.
        if (match.MatchedFile is { } file && GameExeBox.ItemsSource is IEnumerable<ExeItem> items
            && items.FirstOrDefault(i => i.Path is not null && Path.GetFileName(i.Path.Replace('\\', '/')).Equals(file, StringComparison.OrdinalIgnoreCase)) is { } exe
            && _analysis.Candidates.FirstOrDefault(c => c.RelativePath == exe.Path)?.Role is ExecutableRole.Game or ExecutableRole.Utility)
        {
            GameExeBox.SelectedItem = exe;
        }
    }

    private void OnAcceptMatch(object sender, RoutedEventArgs e)
    {
        if (_identity.Best is { } best)
        {
            UseMatch(best);
        }
    }

    private void OnChooseMatch(object sender, RoutedEventArgs e)
    {
        if (_db is null)
        {
            return;
        }

        var dialog = new IdentifyGameWindow(_db, _identity.Matches, TitleBox.Text.Trim(), showDownloadOption: false) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Selected is { } selected)
        {
            UseMatch(selected);
        }
    }

    public Game? Result { get; private set; }

    public bool CopyIntoGamesFolder => CopyBox.IsChecked == true && CopyBox.Visibility == Visibility.Visible;

    public bool InstallNow => InstallNowBox.IsChecked == true;

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (ReadyPanel is null || InstallPanel is null)
        {
            return;
        }

        var install = InstallRadio.IsChecked == true;
        ReadyPanel.Visibility = install ? Visibility.Collapsed : Visibility.Visible;
        InstallPanel.Visibility = install ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTitleChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (InstallFolderBox is not null)
        {
            UpdateInstallFolder();
        }

        UpdateCover();
    }

    private void UpdateInstallFolder()
    {
        if (_installFolderEdited)
        {
            return;
        }

        var title = string.IsNullOrWhiteSpace(TitleBox.Text) ? "Game" : TitleBox.Text;
        InstallFolderBox.Text = Path.Combine(AppState.Current.GamesFolder, DosPath.SafeFolderName(title));
    }

    private void UpdateCover()
    {
        if (CoverInitials is null)
        {
            return;
        }

        var preview = new GameViewModel(new Game { Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? "?" : TitleBox.Text }, string.Empty);
        CoverInitials.Text = preview.Initials;
        CoverPlaceholder.Background = preview.PlaceholderBrush;
        var image = _coverPath is null ? null : new PathToImageConverter().Convert(_coverPath, typeof(ImageSource), "240", System.Globalization.CultureInfo.InvariantCulture) as ImageSource;
        CoverBrush.ImageSource = image;
        CoverImageBorder.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnChooseCover(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var file = Prompts.PickFile(this, "Choose cover art", Prompts.ImageFilter);
        if (file is not null)
        {
            _coverPath = file;
            UpdateCover();
        }
    }

    private void OnBrowseInstallFolder(object sender, RoutedEventArgs e)
    {
        var folder = Prompts.PickFolder(this, "Choose where to install the game", AppState.Current.GamesFolder);
        if (folder is not null)
        {
            InstallFolderBox.Text = folder;
            _installFolderEdited = true;
        }
    }

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            await Prompts.InfoAsync("Title missing", "Please enter a title for the game.");
            return;
        }

        var install = InstallRadio.IsChecked == true;
        string gameFolder;
        if (install)
        {
            gameFolder = InstallFolderBox.Text.Trim();
            if (gameFolder.Length == 0 || !Path.IsPathRooted(gameFolder))
            {
                await Prompts.InfoAsync("Install folder", "Please choose a full folder path to install the game to.");
                return;
            }

            if (Directory.Exists(gameFolder) && Directory.EnumerateFileSystemEntries(gameFolder).Any()
                && !await Prompts.ConfirmAsync("Folder is not empty", $"'{gameFolder}' already contains files. Install into it anyway?", "Use this folder"))
            {
                return;
            }

            _analysis.InstallMedia = FloppyRadio.IsChecked == true ? InstallMediaKind.Floppy : InstallMediaKind.CdRom;
        }
        else
        {
            gameFolder = _analysis.Kind == SourceKind.Folder
                ? _analysis.SourcePath
                : Path.Combine(AppState.Current.GamesFolder, DosPath.SafeFolderName(title)); // saves for disc-based games
            if (_analysis.ImportedConfig is null && GameExeBox.SelectedItem is not ExeItem)
            {
                await Prompts.InfoAsync("Program missing", "Please choose the program that starts the game.");
                return;
            }
        }

        var exe = (GameExeBox.SelectedItem as ExeItem)?.Path;
        var setup = (SetupExeBox.SelectedItem as ExeItem)?.Path;
        var installer = (InstallerBox.SelectedItem as ExeItem)?.Path;

        var game = GameImporter.CreateGame(_analysis, title, gameFolder, install, exe, setup, installer);
        game.ExecutableArguments = string.IsNullOrWhiteSpace(ArgsBox.Text) ? null : ArgsBox.Text.Trim();
        if (_match is not null)
        {
            GameIdentifier.Apply(game, _match, replaceTitle: false);
        }
        if (_coverPath is not null && _coverPath != _analysis.CoverImage)
        {
            game.CoverImage = GameActions.StoreImage(_coverPath, game.Id, "cover");
        }

        Result = game;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
