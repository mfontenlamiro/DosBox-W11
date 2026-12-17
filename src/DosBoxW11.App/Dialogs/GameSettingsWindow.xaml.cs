using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Models;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Dialogs;

/// <summary>Edits one game's details, start-up program, media and emulation settings.</summary>
public partial class GameSettingsWindow : FluentWindow
{
    private readonly GameViewModel _game;
    private readonly GameSettings _working;
    private readonly ObservableCollection<string> _cds;
    private readonly ObservableCollection<string> _floppies;
    private string? _cdFolder;
    private string? _cover;
    private string? _hero;

    public GameSettingsWindow(GameViewModel game)
    {
        InitializeComponent();
        _game = game;
        var m = game.Model;
        Bar.Title = m.Title + " — Settings";

        TitleBox.Text = m.Title;
        DeveloperBox.Text = m.Developer ?? string.Empty;
        PublisherBox.Text = m.Publisher ?? string.Empty;
        GenreBox.Text = m.Genre ?? string.Empty;
        YearBox.Text = m.Year?.ToString() ?? string.Empty;
        FolderBox.Text = m.GameFolder;
        ExeBox.Text = m.Executable ?? string.Empty;
        ArgsBox.Text = m.ExecutableArguments ?? string.Empty;
        SetupBox.Text = m.SetupExecutable ?? string.Empty;
        _cover = m.CoverImage;
        _hero = m.HeroImage;

        _cds = new ObservableCollection<string>(m.CdImages);
        CdList.ItemsSource = _cds;
        _floppies = new ObservableCollection<string>(m.FloppyImages);
        FloppyList.ItemsSource = _floppies;
        _cdFolder = m.CdFolder;
        UpdateCdFolderText();

        // Work on a copy so Cancel discards changes.
        _working = (m.CustomSettings ?? AppState.Current.Settings.DefaultGameSettings).Clone();
        CustomSwitch.IsChecked = m.CustomSettings is not null;
        Editor.DataContext = _working;
        Editor.IsEnabled = CustomSwitch.IsChecked == true;

        CustomAutoexecSwitch.IsChecked = m.CustomAutoexec is not null;
        AutoexecBox.Text = string.Join(Environment.NewLine,
            m.CustomAutoexec ?? LaunchPlanBuilder.BuildAutoexec(m, LaunchMode.Play, EngineKind.Staging, settings: m.EffectiveSettings(AppState.Current.Settings)));
        AutoexecBox.IsReadOnly = CustomAutoexecSwitch.IsChecked != true;
    }

    private void UpdateCdFolderText() =>
        CdFolderText.Text = string.IsNullOrWhiteSpace(_cdFolder) ? string.Empty : $"Folder used as CD when no image is set: {_cdFolder}";

    private void OnCustomToggled(object sender, RoutedEventArgs e) => Editor.IsEnabled = CustomSwitch.IsChecked == true;

    private void OnCustomAutoexecToggled(object sender, RoutedEventArgs e) => AutoexecBox.IsReadOnly = CustomAutoexecSwitch.IsChecked != true;

    private void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        var folder = Prompts.PickFolder(this, "Choose the game folder", FolderBox.Text);
        if (folder is not null)
        {
            FolderBox.Text = folder;
        }
    }

    private void OnCover(object sender, RoutedEventArgs e)
    {
        var file = Prompts.PickFile(this, "Choose cover art", Prompts.ImageFilter);
        if (file is not null)
        {
            _cover = GameActions.StoreImage(file, _game.Id, "cover");
        }
    }

    private void OnHero(object sender, RoutedEventArgs e)
    {
        var file = Prompts.PickFile(this, "Choose a banner image", Prompts.ImageFilter);
        if (file is not null)
        {
            _hero = GameActions.StoreImage(file, _game.Id, "hero");
        }
    }

    private void OnClearArt(object sender, RoutedEventArgs e)
    {
        _cover = null;
        _hero = null;
    }

    private void OnAddCd(object sender, RoutedEventArgs e)
    {
        foreach (var file in Prompts.PickFiles(this, "Add CD images", "CD images|*.iso;*.cue;*.ins;*.img;*.chd;*.mdf|All files|*.*", multiple: true))
        {
            if (!_cds.Contains(file))
            {
                _cds.Add(file);
            }
        }
    }

    private void OnRemoveCd(object sender, RoutedEventArgs e)
    {
        if (CdList.SelectedItem is string s)
        {
            _cds.Remove(s);
        }
        else if (!string.IsNullOrEmpty(_cdFolder))
        {
            _cdFolder = null;
            UpdateCdFolderText();
        }
    }

    private void OnCdFolder(object sender, RoutedEventArgs e)
    {
        var folder = Prompts.PickFolder(this, "Choose a folder to use as the CD-ROM drive");
        if (folder is not null)
        {
            _cdFolder = folder;
            UpdateCdFolderText();
        }
    }

    private void OnAddFloppy(object sender, RoutedEventArgs e)
    {
        foreach (var file in Prompts.PickFiles(this, "Add floppy images", "Floppy images|*.img;*.ima;*.vfd;*.flp|All files|*.*", multiple: true))
        {
            if (!_floppies.Contains(file))
            {
                _floppies.Add(file);
            }
        }
    }

    private void OnRemoveFloppy(object sender, RoutedEventArgs e)
    {
        if (FloppyList.SelectedItem is string s)
        {
            _floppies.Remove(s);
        }
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            await Prompts.InfoAsync("Title missing", "Please enter a title.");
            return;
        }

        int? year = null;
        if (!string.IsNullOrWhiteSpace(YearBox.Text))
        {
            if (!int.TryParse(YearBox.Text.Trim(), out var y) || y < 1970 || y > 2100)
            {
                await Prompts.InfoAsync("Year", "Please enter a year such as 1993, or leave it empty.");
                return;
            }

            year = y;
        }

        var folder = FolderBox.Text.Trim();
        if (folder.Length > 0 && !Directory.Exists(folder)
            && !await Prompts.ConfirmAsync("Folder not found", $"'{folder}' does not exist. Save anyway?", "Save"))
        {
            return;
        }

        var m = _game.Model;
        m.Title = title;
        m.Developer = NullIfEmpty(DeveloperBox.Text);
        m.Publisher = NullIfEmpty(PublisherBox.Text);
        m.Genre = NullIfEmpty(GenreBox.Text);
        m.Year = year;
        m.GameFolder = folder;
        m.Executable = NullIfEmpty(ExeBox.Text);
        m.ExecutableArguments = NullIfEmpty(ArgsBox.Text);
        m.SetupExecutable = NullIfEmpty(SetupBox.Text);
        m.CoverImage = _cover;
        m.HeroImage = _hero;
        m.CdImages = _cds.ToList();
        m.FloppyImages = _floppies.ToList();
        m.CdFolder = _cdFolder;
        m.CustomSettings = CustomSwitch.IsChecked == true ? _working : null;
        m.CustomAutoexec = CustomAutoexecSwitch.IsChecked == true
            ? AutoexecBox.Text.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0).ToList()
            : null;

        DialogResult = true;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
