using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using Wpf.Ui.Controls;

namespace DosBoxW11.App;

public partial class MainWindow : FluentWindow
{
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(3.5) };

    public MainWindow()
    {
        InitializeComponent();
        Instance = this;
        Activity.Changed += UpdateActivity;

        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast.Visibility = Visibility.Collapsed;
        };

        var launcher = AppState.Current.Launcher;
        launcher.Started += OnGameStarted;
        launcher.Finished += OnGameFinished;

        DragEnter += OnDragEnter;
        DragOver += OnDragEnter;
        DragLeave += (_, _) => DropOverlay.Visibility = Visibility.Collapsed;
        Drop += OnDrop;
        Closing += OnClosing;
        Loaded += async (_, _) =>
        {
            await LibraryPage.CheckEngineAsync();
            await UpgradeGogInstallersAsync();

            // Look for games added to the repository folder since last time (in the background).
            _ = AppState.Current.Repository.RefreshAsync();
            await IdentifyNewGamesAsync();
        };
    }

    public static MainWindow? Instance { get; private set; }

    /// <summary>Recognises GOG.com installers in games added by earlier versions, which took them for DOS installers.</summary>
    private static async Task UpgradeGogInstallersAsync()
    {
        var state = Services.AppState.Current;
        var candidates = state.Games.Where(g => g.NeedsInstall && !g.Model.WindowsInstaller).ToList();
        var changed = await Task.Run(() => candidates.Where(g => Core.Detection.CollectionScanner.UpgradeGogInstaller(g.Model)).ToList());

        // Artwork and details now also come from LaunchBox, Steam and GOG: look again for games missing either.
        if (state.Settings.InfoLookupVersion < 3)
        {
            changed.AddRange(state.Games.Where(g => (g.CoverPath is null || g.Model.Description is null) && g.Model.InfoCheckedUtc is not null));
            state.Settings.InfoLookupVersion = 3;
            state.SaveSettings();
        }

        // Titles such as "Captive (1990)(Mindscape Inc)" from earlier versions: clean them and look the games up again.
        changed.AddRange(state.Games.Where(g => g.Model.DatabaseName is null && Core.Detection.GameImporter.CleanReleaseName(g.Model)));
        foreach (var g in changed)
        {
            g.Model.InfoCheckedUtc = null;
            g.Refresh();
        }

        if (changed.Count > 0)
        {
            state.SaveLibrary();
            Instance?.LibraryPage.RefreshView();
        }
    }

    /// <summary>Identifies games that were never looked up and downloads their artwork and description.</summary>
    private async Task IdentifyNewGamesAsync()
    {
        var state = Services.AppState.Current;
        if (!state.Settings.DownloadGameInfo || state.Games.All(g => g.Model.InfoCheckedUtc is not null))
        {
            return;
        }

        using var activity = Activity.Begin("Recognising your games…", canCancel: true);
        try
        {
            var updated = await state.Info.IdentifyLibraryAsync(onlyNew: true, activity.Token, new Progress<string>(activity.Report));
            if (updated > 0)
            {
                ShowToast(updated == 1 ? "Downloaded cover art and information for 1 game." : $"Downloaded cover art and information for {updated} games.");
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex);
        }
    }

    public void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public void ShowLibrary(GameViewModel? select = null)
    {
        LibraryTab.IsChecked = true;
        if (select is not null)
        {
            LibraryPage.Select(select);
        }
    }

    public void ShowSettings() => SettingsTab.IsChecked = true;

    private void OnLibraryTab(object sender, RoutedEventArgs e)
    {
        if (LibraryPage is null)
        {
            return;
        }

        AppState.Current.SaveSettings();
        SettingsPage.Visibility = Visibility.Collapsed;
        RepositoryPage.Visibility = Visibility.Collapsed;
        LibraryPage.Visibility = Visibility.Visible;
        _ = LibraryPage.CheckEngineAsync();
    }

    private void OnRepositoryTab(object sender, RoutedEventArgs e)
    {
        AppState.Current.SaveSettings();
        LibraryPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Collapsed;
        RepositoryPage.Visibility = Visibility.Visible;
        RepositoryPage.OnShown();
    }

    private void OnSettingsTab(object sender, RoutedEventArgs e)
    {
        LibraryPage.Visibility = Visibility.Collapsed;
        RepositoryPage.Visibility = Visibility.Collapsed;
        SettingsPage.Visibility = Visibility.Visible;
        SettingsPage.Refresh();
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e) => await GameActions.AddFolderAsync(this);

    private async void OnImportCollection(object sender, RoutedEventArgs e) => await GameActions.ImportCollectionAsync(this);

    /// <summary>Shows the spinning activity indicator while the launcher works in the background.</summary>
    private void UpdateActivity()
    {
        var current = Activity.Current;
        ActivityPanel.Visibility = current is null ? Visibility.Collapsed : Visibility.Visible;
        if (current is null)
        {
            return;
        }

        ActivityText.Text = current.Text;
        ActivityText.ToolTip = current.Text;
        var others = Activity.Count - 1;
        ActivityCount.Text = others > 0 ? $"(+{others} more)" : string.Empty;
        ActivityCancel.Visibility = current.CanCancel ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCancelActivity(object sender, RoutedEventArgs e) => Activity.Current?.Cancel();

    private async void OnAddFile(object sender, RoutedEventArgs e) => await GameActions.AddFilesAsync(this);

    private void OnGameStarted(object? sender, GameViewModel game)
    {
        if (AppState.Current.Launcher.RunningUnattended)
        {
            return; // background install: shown by the activity indicator
        }

        NowPlayingBar.DataContext = game;
        NowPlayingBar.Visibility = Visibility.Visible;
        if (AppState.Current.Settings.MinimizeWhilePlaying)
        {
            WindowState = WindowState.Minimized;
        }
    }

    private void OnGameFinished(object? sender, SessionResult result)
    {
        if (result.Unattended)
        {
            LibraryPage.RefreshView();
            return;
        }

        NowPlayingBar.Visibility = Visibility.Collapsed;
        NowPlayingBar.DataContext = null;
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        LibraryPage.RefreshView();
    }

    private void OnShowGame(object sender, RoutedEventArgs e) => AppState.Current.Launcher.Focus();

    private async void OnStopGame(object sender, RoutedEventArgs e)
    {
        var game = AppState.Current.Launcher.Running;
        if (game is null)
        {
            return;
        }

        if (await Prompts.ConfirmAsync($"Stop {game.Title}?", "Unsaved progress in the game will be lost.", "Stop game"))
        {
            AppState.Current.Launcher.Stop();
        }
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            await GameActions.AddPathsAsync(this, paths);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        AppState.Current.SaveSettings();
        AppState.Current.SaveLibrary();
        AppState.Current.Repository.Save();
    }
}
