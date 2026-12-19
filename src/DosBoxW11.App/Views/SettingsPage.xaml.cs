using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Models;

namespace DosBoxW11.App.Views;

/// <summary>Global launcher settings.</summary>
public partial class SettingsPage : UserControl
{
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        DefaultsEditor.DataContext = Settings.DefaultGameSettings;
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        VersionText.Text = $"DOSBox W11 {version?.ToString(3)}";
    }

    private static AppSettings Settings => AppState.Current.Settings;

    private Window Owner => Window.GetWindow(this)!;

    /// <summary>Re-reads everything from the settings (called when the page is shown).</summary>
    public void Refresh()
    {
        _loading = true;
        try
        {
            var engine = AppState.Current.Engines.Resolve(Settings);
            EngineTitle.Text = engine is null ? "No engine found" : engine.DisplayName;
            EngineStatus.Text = engine?.Path ?? "Download DOSBox Staging (recommended) or choose an existing dosbox.exe / dosbox-x.exe.";
            DownloadButton.Content = engine?.Kind == EngineKind.Staging ? "Update DOSBox Staging" : "Download DOSBox Staging";

            EngineKindBox.SelectedItem = Settings.EngineKindOverride is { } k
                ? UiOptions.Engines.First(o => o.Value is EngineKind ek && ek == k)
                : UiOptions.Engines[0];

            var tfe = AppState.Current.Engines.ResolveForceEngine(Settings);
            ForceEngineTitle.Text = tfe is null ? "The Force Engine (not installed)" : EngineManager.ForceEngineDisplayName(tfe);
            ForceEngineStatus.Text = tfe ?? "Optional. Plays STAR WARS: Dark Forces natively in 4K; turn it on in the game's page.";
            ForceEngineDownloadButton.Content = tfe is not null && AppState.Current.Engines.IsOwnForceEngine(tfe) ? "Update" : "Download";

            var monitors = MonitorService.GetMonitors();
            MonitorBox.ItemsSource = monitors.Count > 0 ? monitors : null;
            if (monitors.Count == 0)
            {
                MonitorBox.ItemsSource = new[] { "Primary monitor" };
                MonitorBox.SelectedIndex = 0;
            }
            else
            {
                MonitorBox.SelectedIndex = Math.Clamp(Settings.GameDisplayIndex, 0, monitors.Count - 1);
            }

            KeepOnMonitorSwitch.IsChecked = Settings.KeepGameOnGameMonitor;
            ConfineCursorSwitch.IsChecked = Settings.ConfineCursorToGameMonitor;
            MinimizeSwitch.IsChecked = Settings.MinimizeWhilePlaying;
            QuietSwitch.IsChecked = Settings.QuietStartup;
            GameInfoSwitch.IsChecked = Settings.DownloadGameInfo;

            SoundFontText.Text = Settings.SoundFont ?? "Not set — DOSBox Staging uses its default SoundFont if one is installed.";
            Mt32Text.Text = Settings.Mt32RomFolder ?? "Not set — needed for Roland MT-32 music.";
            GamesFolderText.Text = AppState.Current.GamesFolder;
            var repository = AppState.Current.Repository.Folder;
            RepositoryFolderText.Text = repository
                ?? "Not set — choose the folder with your game collection to browse it in the Repository tab.";
            ClearRepositoryButton.IsEnabled = OpenRepositoryButton.IsEnabled = repository is not null;
            DataFolderText.Text = AppState.Current.Paths.DataRoot;
            ThemeBox.SelectedItem = UiOptions.Themes.First(o => (AppTheme)o.Value == Settings.Theme);

            DefaultsEditor.DataContext = null;
            DefaultsEditor.DataContext = Settings.DefaultGameSettings;
        }
        finally
        {
            _loading = false;
        }
    }

    private void Save() => AppState.Current.SaveSettings();

    private void OnBrowseEngine(object sender, RoutedEventArgs e)
    {
        var file = Prompts.PickFile(Owner, "Choose the DOSBox program", "DOSBox|dosbox.exe;dosbox-x.exe;DOSBox.exe|Programs|*.exe");
        if (file is null)
        {
            return;
        }

        Settings.EnginePath = file;
        Save();
        Refresh();
    }

    private void OnBrowseForceEngine(object sender, RoutedEventArgs e)
    {
        var file = Prompts.PickFile(Owner, "Choose The Force Engine", "The Force Engine|TheForceEngine.exe|Programs|*.exe");
        if (file is null)
        {
            return;
        }

        Settings.ForceEnginePath = file;
        Save();
        Refresh();
    }

    private async void OnDownloadForceEngine(object sender, RoutedEventArgs e)
    {
        if (await GameActions.DownloadForceEngineAsync(Owner))
        {
            Refresh();
        }
    }

    private async void OnDownloadEngine(object sender, RoutedEventArgs e)
    {
        if (await GameActions.DownloadEngineAsync(Owner))
        {
            Refresh();
        }
    }

    private void OnEngineKindChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || EngineKindBox.SelectedItem is not ValueOption option)
        {
            return;
        }

        Settings.EngineKindOverride = option.Value is EngineKind k ? k : null;
        Save();
        Refresh();
    }

    private void OnMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MonitorBox.SelectedItem is not MonitorInfo monitor)
        {
            return;
        }

        Settings.GameDisplayIndex = monitor.Index;
        Save();
    }

    private async void OnIdentifyAll(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this)!;
        IdentifyAllButton.IsEnabled = false;
        try
        {
            foreach (var game in AppState.Current.Games)
            {
                if (game.Model.DatabaseName is null || game.CoverPath is null)
                {
                    game.Model.InfoCheckedUtc = null;
                }
            }

            var updated = await Dialogs.ProgressWindow.RunAsync(owner, "Identifying games", async (progress, ct) =>
            {
                progress.Report((0, "Recognising games and downloading artwork…"));
                return await AppState.Current.Info.IdentifyLibraryAsync(onlyNew: true, ct);
            });
            var missing = AppState.Current.Games.Count(g => g.Model.DatabaseName is null);
            await Prompts.InfoAsync(
                "Identify all games",
                (updated == 1 ? "Downloaded information for 1 game." : $"Downloaded information for {updated} games.")
                + (missing > 0 ? $"\n\n{missing} game(s) could not be recognised automatically. Open a game and choose More → Identify game to pick it by name." : string.Empty));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IdentifyAllButton.IsEnabled = true;
        }
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        Settings.KeepGameOnGameMonitor = KeepOnMonitorSwitch.IsChecked == true;
        Settings.ConfineCursorToGameMonitor = ConfineCursorSwitch.IsChecked == true;
        Settings.MinimizeWhilePlaying = MinimizeSwitch.IsChecked == true;
        Settings.QuietStartup = QuietSwitch.IsChecked == true;
        Settings.DownloadGameInfo = GameInfoSwitch.IsChecked == true;
        Save();
    }

    private void OnBrowseSoundFont(object sender, RoutedEventArgs e)
    {
        var file = Prompts.PickFile(Owner, "Choose a SoundFont", "SoundFonts|*.sf2;*.sf3|All files|*.*");
        if (file is not null)
        {
            Settings.SoundFont = file;
            Save();
            Refresh();
        }
    }

    private void OnClearSoundFont(object sender, RoutedEventArgs e)
    {
        Settings.SoundFont = null;
        Save();
        Refresh();
    }

    private void OnBrowseMt32(object sender, RoutedEventArgs e)
    {
        var folder = Prompts.PickFolder(Owner, "Choose the folder with the MT-32 ROM files");
        if (folder is not null)
        {
            Settings.Mt32RomFolder = folder;
            Save();
            Refresh();
        }
    }

    private void OnClearMt32(object sender, RoutedEventArgs e)
    {
        Settings.Mt32RomFolder = null;
        Save();
        Refresh();
    }

    private void OnBrowseGamesFolder(object sender, RoutedEventArgs e)
    {
        var folder = Prompts.PickFolder(Owner, "Choose where new games are extracted and installed", AppState.Current.GamesFolder);
        if (folder is not null)
        {
            Settings.GamesFolder = folder;
            Save();
            Refresh();
        }
    }

    private void OnBrowseRepositoryFolder(object sender, RoutedEventArgs e)
    {
        var repository = AppState.Current.Repository;
        var folder = Prompts.PickFolder(Owner, "Choose the folder that holds your game collection", repository.Folder);
        if (folder is not null)
        {
            repository.SetFolder(folder);
            Refresh();
        }
    }

    private void OnClearRepositoryFolder(object sender, RoutedEventArgs e)
    {
        AppState.Current.Repository.SetFolder(null);
        Refresh();
    }

    private void OnOpenRepositoryFolder(object sender, RoutedEventArgs e) => GameActions.OpenFolder(AppState.Current.Repository.Folder);

    private void OnOpenGamesFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppState.Current.GamesFolder);
        GameActions.OpenFolder(AppState.Current.GamesFolder);
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e) => GameActions.OpenFolder(AppState.Current.Paths.DataRoot);

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedItem is not ValueOption option)
        {
            return;
        }

        Settings.Theme = (AppTheme)option.Value;
        Save();
        App.ApplyTheme(Settings.Theme);
    }
}
