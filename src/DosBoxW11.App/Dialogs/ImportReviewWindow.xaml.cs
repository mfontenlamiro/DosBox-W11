using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Dialogs;

/// <summary>One game found in a folder of games, shown before anything is added.</summary>
public sealed class ImportReviewItem : INotifyPropertyChanged
{
    private static readonly Brush ReadyBrush = Frozen(Color.FromRgb(0x2E, 0xA0, 0x43));
    private static readonly Brush InstallBrush = Frozen(Color.FromRgb(0xD9, 0x77, 0x06));
    private static readonly Brush SkipBrush = Frozen(Color.FromRgb(0x6E, 0x76, 0x81));

    private bool _include;

    public ImportReviewItem(CollectionEntry entry, string root, ImportAnalysis? analysis, IdentifyResult identity, ImportOutcome outcome, string? error = null)
    {
        Entry = entry;
        Analysis = analysis;
        Identity = identity;
        Outcome = outcome;
        Error = error;
        _include = outcome is ImportOutcome.Ready or ImportOutcome.NeedsInstall;

        var match = identity.Confident;
        Title = match?.Title ?? analysis?.SuggestedTitle ?? entry.Name;
        var source = Path.GetRelativePath(root, entry.Path);
        var details = new List<string>();
        if (match?.Year is { } year)
        {
            details.Add(year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (match?.Genre is { Length: > 0 } genre)
        {
            details.Add(genre);
        }

        details.Add(source);
        if (match is null)
        {
            details.Add("not recognised, keeps its file name");
        }

        Detail = string.Join("  ·  ", details);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CollectionEntry Entry { get; }

    /// <summary>The analysis to reuse when adding (ZIP and 7z archives are analysed again after extracting).</summary>
    public ImportAnalysis? Analysis { get; }

    public IdentifyResult Identity { get; }

    public ImportOutcome Outcome { get; }

    public string? Error { get; }

    public string Title { get; }

    public string Detail { get; }

    public bool CanAdd => Outcome is ImportOutcome.Ready or ImportOutcome.NeedsInstall;

    public bool Include
    {
        get => _include && CanAdd;
        set
        {
            if (_include != value)
            {
                _include = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Include)));
            }
        }
    }

    public string StatusText => Outcome switch
    {
        ImportOutcome.Ready => "READY TO PLAY",
        ImportOutcome.NeedsInstall => Analysis?.GogInstaller is not null ? "GOG INSTALLER" : "NEEDS INSTALLING",
        ImportOutcome.WindowsOnly => "WINDOWS GAME",
        _ => "CAN'T BE ADDED",
    };

    public SymbolRegular StatusIcon => Outcome switch
    {
        ImportOutcome.Ready => SymbolRegular.CheckmarkCircle24,
        ImportOutcome.NeedsInstall => SymbolRegular.Wrench24,
        ImportOutcome.WindowsOnly => SymbolRegular.Window24,
        _ => SymbolRegular.DismissCircle24,
    };

    public Brush StatusBackground => Outcome switch
    {
        ImportOutcome.Ready => ReadyBrush,
        ImportOutcome.NeedsInstall => InstallBrush,
        _ => SkipBrush,
    };

    public string StatusHelp => Outcome switch
    {
        ImportOutcome.Ready => "The game's program was found. It is added ready to play.",
        ImportOutcome.NeedsInstall => Analysis?.GogInstaller is not null
            ? "A GOG.com installer. It runs on Windows without questions and the game's own DOSBox settings are used."
            : "Only an installer was found. The game must be installed before it can be played.",
        ImportOutcome.WindowsOnly => Analysis?.GogInstaller is not null
            ? "A GOG.com installer for a game released after the DOS era, so most likely a Windows game. DOSBox runs DOS games only."
            : "Only Windows programs were found. This is a Windows game; DOSBox runs DOS games only.",
        _ => Error ?? "No DOS program or installer was found, so this cannot be added.",
    };

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

/// <summary>Shows every game found in a folder of games and what will happen to each before adding them.</summary>
public partial class ImportReviewWindow : FluentWindow
{
    private readonly IReadOnlyList<ImportReviewItem> _items;
    private readonly ListCollectionView _view;

    public ImportReviewWindow(string folder, IReadOnlyList<ImportReviewItem> items, int alreadyInLibrary, string gamesFolder, bool autoInstallSupported)
    {
        InitializeComponent();
        _items = items;
        foreach (var item in items)
        {
            item.PropertyChanged += (_, _) => UpdateAddButton();
        }

        var ready = items.Count(i => i.Outcome == ImportOutcome.Ready);
        var install = items.Count(i => i.Outcome == ImportOutcome.NeedsInstall);
        var skip = items.Count(i => !i.CanAdd);

        Heading.Text = items.Count == 1 ? "1 new game found" : $"{items.Count} new games found";
        SubHeading.Text = $"In {folder}" + (alreadyInLibrary > 0 ? $"  ({alreadyInLibrary} already in your library are not shown)" : string.Empty)
            + ". Untick any game you don't want to add.";
        ReadyCount.Text = $"{ready} ready to play";
        InstallCount.Text = $"{install} need installing";
        SkipCount.Text = $"{skip} can't be added";

        AutoInstallText.Text = install == 1
            ? "Try to install the game that needs installing automatically"
            : $"Try to install the {install} games that need installing automatically";
        if (install == 0)
        {
            AutoInstallBox.Visibility = Visibility.Collapsed;
            AutoInstallHelp.Visibility = Visibility.Collapsed;
        }
        else if (!autoInstallSupported)
        {
            AutoInstallBox.IsChecked = false;
            AutoInstallBox.IsEnabled = false;
            AutoInstallHelp.Text = "Automatic installs need DOSBox Staging (Settings → DOSBox engine). These games will be marked as needing installation.";
        }

        FolderText.Text = $"Games that are ready to play stay where they are; nothing is copied or moved. Installs and archives (ZIP, 7z) go to {gamesFolder} (change this in Settings → Library → Games folder).";

        _view = new ListCollectionView(items.ToList()) { Filter = Matches };
        GameList.ItemsSource = _view;
        FilterBox.SelectedIndex = 0;
        UpdateAddButton();
    }

    /// <summary>The games the user chose to add.</summary>
    public IReadOnlyList<ImportReviewItem> Selected => _items.Where(i => i.Include).ToList();

    public bool AutoInstall => AutoInstallBox.IsEnabled && AutoInstallBox.Visibility == Visibility.Visible && AutoInstallBox.IsChecked == true;

    private bool Matches(object o) => o is ImportReviewItem item && (FilterBox?.SelectedIndex ?? 0) switch
    {
        1 => item.Outcome == ImportOutcome.Ready,
        2 => item.Outcome == ImportOutcome.NeedsInstall,
        3 => !item.CanAdd,
        _ => true,
    };

    private void UpdateAddButton()
    {
        var n = _items.Count(i => i.Include);
        AddButton.Content = n == 1 ? "Add 1 game" : $"Add {n} games";
        AddButton.IsEnabled = n > 0;
    }

    private void OnFilterChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => _view?.Refresh();

    private void OnSelectAll(object sender, RoutedEventArgs e) => SetVisible(true);

    private void OnSelectNone(object sender, RoutedEventArgs e) => SetVisible(false);

    private void SetVisible(bool include)
    {
        foreach (var item in _view.Cast<ImportReviewItem>())
        {
            item.Include = include;
        }
    }

    private void OnAdd(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
