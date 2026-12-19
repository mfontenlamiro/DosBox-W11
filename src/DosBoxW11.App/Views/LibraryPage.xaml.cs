using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;

namespace DosBoxW11.App.Views;

/// <summary>The Steam-style library: sidebar list, home shelves and the game page.</summary>
public partial class LibraryPage : UserControl
{
    private readonly ListCollectionView _sidebarView;
    private readonly ListCollectionView _gridView;
    private bool _suppressSelection;

    public LibraryPage()
    {
        InitializeComponent();
        var games = AppState.Current.Games;

        _sidebarView = new ListCollectionView(games) { Filter = Matches };
        _sidebarView.SortDescriptions.Add(new SortDescription(nameof(GameViewModel.Title), ListSortDirection.Ascending));
        _sidebarView.IsLiveSorting = true;
        _sidebarView.LiveSortingProperties.Add(nameof(GameViewModel.Title));
        GameList.ItemsSource = _sidebarView;
        if (AppState.Current.Settings.SidebarWidth == 290)
        {
            // The old default: the list is wider now that covers and titles are bigger.
            AppState.Current.Settings.SidebarWidth = Core.Models.AppSettings.DefaultSidebarWidth;
        }

        SidebarColumn.Width = new GridLength(Math.Clamp(AppState.Current.Settings.SidebarWidth, SidebarColumn.MinWidth, SidebarColumn.MaxWidth));

        _gridView = new ListCollectionView(games) { Filter = Matches };
        GameGrid.ItemsSource = _gridView;

        SortBox.SelectedItem = UiOptions.Sorts.Contains(AppState.Current.Settings.LibrarySort)
            ? AppState.Current.Settings.LibrarySort
            : UiOptions.Sorts[0];

        games.CollectionChanged += (_, _) => RefreshView();
        RefreshView();
    }

    /// <summary>Shows a game's page (or the home view when null).</summary>
    public void Select(GameViewModel? game)
    {
        _suppressSelection = true;
        GameList.SelectedItem = game;
        _suppressSelection = false;
        ShowGame(game);
    }

    /// <summary>Shows how many games still need installing, with a button to install them automatically.</summary>
    private void UpdateInstallBanner()
    {
        var games = AppState.Current.Games;
        var pending = games.Count(g => g.NeedsInstall && !g.IsWindowsGame);
        var manual = games.Count(g => g.ManualInstallNeeded);
        var windows = games.Count(g => g.IsWindowsGame);
        InstallBanner.Visibility = pending + windows > 0 && IsDefaultFilter ? Visibility.Visible : Visibility.Collapsed;
        if (pending == 0)
        {
            InstallBannerTitle.Text = windows == 1 ? "1 Windows game can't run here" : $"{windows} Windows games can't run here";
            InstallBannerText.Text = "Their installers are Windows programs (marked WINDOWS GAME). DOSBox runs DOS games only; you can remove them from the library.";
            AutoInstallButton.Visibility = Visibility.Collapsed;
            return;
        }

        InstallBannerTitle.Text = (pending == 1 ? "1 game needs installing" : $"{pending} games need installing")
            + (windows > 0 ? $" ({windows} Windows game{(windows == 1 ? string.Empty : "s")} can't run here)" : string.Empty);
        var auto = pending - manual;
        var running = AutoInstaller.IsRunning;
        string which = manual == 0 ? (auto == 1 ? "it" : "them") : (auto == 1 ? "the other one" : $"the other {auto}");
        InstallBannerText.Text = running
            ? "Automatic installs are running. Follow the progress at the top right; you can keep using the launcher meanwhile."
            : manual == pending
                ? "Automatic install did not work for these games (marked MANUAL INSTALL); each game's page says why. Open one and click INSTALL to run its installer yourself, or try the automatic install again."
                : (manual > 0 ? $"{manual} of them need a manual install (marked MANUAL INSTALL). " : string.Empty)
                  + $"DOSBox W11 can try to install {which} by itself (experimental): each installer runs minimised and presses Enter to accept the suggested choices.";

        AutoInstallButton.Content = auto > 0 ? "Install automatically" : "Try again";
        AutoInstallButton.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnAutoInstallAll(object sender, RoutedEventArgs e)
    {
        // Games not tried yet; when every game has been tried, try them all again.
        var pending = AppState.Current.Games.Where(g => g.NeedsInstall && !g.IsWindowsGame).ToList();
        var fresh = pending.Where(g => !g.ManualInstallNeeded).ToList();
        var games = fresh.Count > 0 ? fresh : pending;
        var task = AutoInstaller.InstallAsync(games);
        UpdateInstallBanner();
        await task;
        RefreshView();
    }

    private void OnShowNeedInstall(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        FilterBox.SelectedIndex = 2;
    }

    public void RefreshView()
    {
        _sidebarView.Refresh();
        ApplySort();
        var games = AppState.Current.Games;
        RecentList.ItemsSource = games.Where(g => g.Model.LastPlayedUtc is not null)
            .OrderByDescending(g => g.Model.LastPlayedUtc)
            .Take(6)
            .ToList();
        RecentShelf.Visibility = RecentList.Items.Count > 0 && IsDefaultFilter ? Visibility.Visible : Visibility.Collapsed;

        var empty = games.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        AllHeader.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        GameGrid.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;

        UpdateInstallBanner();
        var shown = _sidebarView.Count;
        CountText.Text = shown == games.Count ? $"{games.Count} game{(games.Count == 1 ? string.Empty : "s")}" : $"{shown} of {games.Count} games";
        AllTitle.Text = IsDefaultFilter ? $"All games ({shown})" : $"{FilterBox.SelectedItem} ({shown})";

        if (DetailsView.Game is { } current)
        {
            if (!games.Contains(current))
            {
                ShowGame(null);
            }
            else
            {
                DetailsView.Reload();
            }
        }
    }

    public async Task CheckEngineAsync()
    {
        var found = await Task.Run(() => AppState.Current.Engines.Resolve(AppState.Current.Settings));
        EngineBanner.Visibility = found is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool IsDefaultFilter => FilterBox.SelectedIndex <= 0 && string.IsNullOrWhiteSpace(SearchBox.Text);

    private bool Matches(object item)
    {
        if (item is not GameViewModel g)
        {
            return false;
        }

        var search = SearchBox?.Text?.Trim();
        if (!string.IsNullOrEmpty(search)
            && !g.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            && !(g.Model.Developer?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false)
            && !(g.Model.Genre?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false))
        {
            return false;
        }

        return (FilterBox?.SelectedIndex ?? 0) switch
        {
            1 => g.IsInstalled,
            2 => !g.IsInstalled,
            3 => g.Favorite,
            4 => g.Model.LastPlayedUtc is not null,
            _ => true,
        };
    }

    private void ApplySort()
    {
        var sort = SortBox.SelectedItem as string ?? "Name";
        using (_gridView.DeferRefresh())
        {
            _gridView.SortDescriptions.Clear();
            _gridView.CustomSort = sort switch
            {
                "Recently played" => Comparer<GameViewModel>.Create((a, b) =>
                    Nullable.Compare(b.Model.LastPlayedUtc, a.Model.LastPlayedUtc) is var c && c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase)).AsNonGeneric(),
                "Most played" => Comparer<GameViewModel>.Create((a, b) =>
                    b.Model.PlayTimeSeconds.CompareTo(a.Model.PlayTimeSeconds) is var c && c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase)).AsNonGeneric(),
                "Recently added" => Comparer<GameViewModel>.Create((a, b) => b.Model.AddedUtc.CompareTo(a.Model.AddedUtc)).AsNonGeneric(),
                _ => Comparer<GameViewModel>.Create((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase)).AsNonGeneric(),
            };
        }
    }

    private void ShowGame(GameViewModel? game)
    {
        DetailsView.Game = game;
        DetailsView.Visibility = game is null ? Visibility.Collapsed : Visibility.Visible;
        HomeView.Visibility = game is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHome(object sender, RoutedEventArgs e) => Select(null);

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _gridView.Refresh();
        RefreshView();
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_gridView is null)
        {
            return;
        }

        _gridView.Refresh();
        RefreshView();
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_gridView is null)
        {
            return;
        }

        AppState.Current.Settings.LibrarySort = SortBox.SelectedItem as string ?? "Name";
        ApplySort();
    }

    private void OnGameSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || GameList.SelectedItem is not GameViewModel game)
        {
            return;
        }

        if (_deleteMode)
        {
            // While deleting, clicking a game ticks or unticks it.
            game.IsMarked = !game.IsMarked;
            _suppressSelection = true;
            GameList.SelectedItem = null;
            _suppressSelection = false;
            return;
        }

        ShowGame(game);
    }

    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GameViewModel game })
        {
            Select(game);
        }
    }

    private void OnCardRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: GameViewModel game } element)
        {
            return;
        }

        var menu = BuildGameMenu(Window.GetWindow(this)!, game, RefreshView);
        menu.PlacementTarget = element;
        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>The right-click menu of a game, used everywhere a game is shown.</summary>
    internal static ContextMenu BuildGameMenu(Window owner, GameViewModel game, Action refresh)
    {
        var m = game.Model;
        var menu = new ContextMenu();
        menu.Items.Add(Item(game.IsRunning ? "Show game" : game.IsInstalled ? "Play" : "Install", SymbolRegular.Play24, async () =>
        {
            if (game.IsRunning)
            {
                AppState.Current.Launcher.Focus();
            }
            else
            {
                await GameActions.PlayAsync(owner, game);
            }
        }));
        menu.Items.Add(new Separator());

        var gameFolder = Item("Open game folder", SymbolRegular.FolderOpen24, () => GameActions.OpenFolder(m.GameFolder));
        gameFolder.IsEnabled = Directory.Exists(m.GameFolder);
        gameFolder.ToolTip = m.GameFolder;
        menu.Items.Add(gameFolder);

        // Where the game was installed from, or where its CD / floppy images are.
        var originals = new[] { m.InstallSourceFolder, m.CdFolder }
            .Concat(m.CdImages.Concat(m.InstallImages).Concat(m.FloppyImages).Select(Path.GetDirectoryName))
            .FirstOrDefault(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f)
                                 && !string.Equals(Path.GetFullPath(f), Path.GetFullPath(m.GameFolder), StringComparison.OrdinalIgnoreCase));
        if (originals is not null)
        {
            var item = Item("Open installation files folder", SymbolRegular.FolderOpen24, () => GameActions.OpenFolder(originals));
            item.ToolTip = originals;
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Settings", SymbolRegular.Settings24, () => GameActions.EditSettings(owner, game)));
        menu.Items.Add(Item(game.Favorite ? "Remove from favorites" : "Add to favorites", SymbolRegular.Star24, () =>
        {
            game.Favorite = !game.Favorite;
            AppState.Current.SaveLibrary();
            refresh();
        }));
        menu.Items.Add(Item("Identify game and download info…", SymbolRegular.Search24, async () => await GameActions.IdentifyAsync(owner, game)));
        if (game.IsInstalled)
        {
            menu.Items.Add(Item("Create desktop shortcut", SymbolRegular.Desktop24, () => GameActions.CreateShortcut(game)));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Remove from library…", SymbolRegular.Delete24, async () => await GameActions.RemoveAsync(owner, game)));
        return menu;
    }

    internal static MenuItem Item(string header, SymbolRegular icon, Action action)
    {
        var item = new MenuItem { Header = header, Icon = new SymbolIcon { Symbol = icon } };
        item.Click += (_, _) => action();
        return item;
    }

    // ---- Deleting several games: tick boxes in the game list --------------------------------------

    private bool _deleteMode;

    /// <summary>Shows tick boxes in the game list; <paramref name="mark"/> starts ticked.</summary>
    public void StartDeleteMode(GameViewModel? mark = null)
    {
        _deleteMode = true;
        foreach (var g in AppState.Current.Games)
        {
            g.IsMarked = ReferenceEquals(g, mark);
            g.SelectMode = true;
            g.PropertyChanged -= OnGameMarkChanged;
            g.PropertyChanged += OnGameMarkChanged;
        }

        ListFooter.Visibility = Visibility.Collapsed;
        DeleteBar.Visibility = Visibility.Visible;
        UpdateMarked();
    }

    private void StopDeleteMode()
    {
        _deleteMode = false;
        foreach (var g in AppState.Current.Games)
        {
            g.PropertyChanged -= OnGameMarkChanged;
            g.SelectMode = false;
            g.IsMarked = false;
        }

        ListFooter.Visibility = Visibility.Visible;
        DeleteBar.Visibility = Visibility.Collapsed;
    }

    private void OnGameMarkChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameViewModel.IsMarked))
        {
            UpdateMarked();
        }
    }

    private void UpdateMarked()
    {
        var n = AppState.Current.Games.Count(g => g.IsMarked);
        MarkedText.Text = n == 1 ? "1 game ticked" : $"{n} games ticked";
        DeleteMarkedButton.Content = n == 1 ? "Delete 1 game" : $"Delete {n} games";
        DeleteMarkedButton.IsEnabled = n > 0;
    }

    private void OnStartDelete(object sender, RoutedEventArgs e) => StartDeleteMode();

    private void OnSidebarResized(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        AppState.Current.Settings.SidebarWidth = Math.Round(SidebarColumn.ActualWidth);
        AppState.Current.SaveSettings();
    }

    private void OnSidebarReset(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        SidebarColumn.Width = new GridLength(Core.Models.AppSettings.DefaultSidebarWidth);
        AppState.Current.Settings.SidebarWidth = Core.Models.AppSettings.DefaultSidebarWidth;
        AppState.Current.SaveSettings();
    }

    private void OnCancelDelete(object sender, RoutedEventArgs e) => StopDeleteMode();

    private void OnMarkAll(object sender, RoutedEventArgs e)
    {
        // Only the games shown (after search and filter).
        foreach (var g in _sidebarView.Cast<GameViewModel>().ToList())
        {
            g.IsMarked = true;
        }
    }

    private void OnMarkNone(object sender, RoutedEventArgs e)
    {
        foreach (var g in AppState.Current.Games)
        {
            g.IsMarked = false;
        }
    }

    private async void OnDeleteMarked(object sender, RoutedEventArgs e)
    {
        var marked = AppState.Current.Games.Where(g => g.IsMarked).ToList();
        if (await GameActions.RemoveManyAsync(marked))
        {
            StopDeleteMode();
            RefreshView();
        }
    }

    private async void OnAddFolder(object sender, RoutedEventArgs e) => await GameActions.AddFolderAsync(Window.GetWindow(this)!);

    private async void OnImportCollection(object sender, RoutedEventArgs e) => await GameActions.ImportCollectionAsync(Window.GetWindow(this)!);

    private async void OnAddFile(object sender, RoutedEventArgs e) => await GameActions.AddFilesAsync(Window.GetWindow(this)!);

    private void OnEngineSettings(object sender, RoutedEventArgs e) => MainWindow.Instance?.ShowSettings();

    private async void OnDownloadEngine(object sender, RoutedEventArgs e)
    {
        await GameActions.DownloadEngineAsync(Window.GetWindow(this)!);
        await CheckEngineAsync();
    }
}

internal static class ComparerExtensions
{
    /// <summary>Wraps a generic comparer for <see cref="ListCollectionView.CustomSort"/>.</summary>
    public static System.Collections.IComparer AsNonGeneric<T>(this IComparer<T> comparer) => new Wrapper<T>(comparer);

    private sealed class Wrapper<T>(IComparer<T> inner) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y) => x is T a && y is T b ? inner.Compare(a, b) : 0;
    }
}
