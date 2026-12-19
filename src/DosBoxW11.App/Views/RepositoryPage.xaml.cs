using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using Wpf.Ui.Controls;
using MenuItem = System.Windows.Controls.MenuItem;

namespace DosBoxW11.App.Views;

/// <summary>
/// The Repository tab: the games in a folder of the user's choice, with cover art and details, to browse
/// and add to the library one by one.
/// </summary>
public partial class RepositoryPage : UserControl
{
    private static readonly string[] Filters =
    {
        "All games",
        "Not in my library",
        "In my library",
        "Ready to play",
        "Need installing",
        "Can't be added",
        "Not recognised",
    };

    // Card width (168) plus its right margin (18): how many covers fit in a row.
    private const double CardStride = 186;

    private readonly ICollectionView _view;
    private readonly ObservableCollection<RepositoryRow> _rows = new();
    private readonly DispatcherTimer _rowsTimer;
    private string _search = string.Empty;
    private int _columns = 1;

    public RepositoryPage()
    {
        InitializeComponent();
        _view = CollectionViewSource.GetDefaultView(Repo.Groups);
        _view.Filter = o => o is RepositoryGroupViewModel g && Matches(g);
        RepoRows.ItemsSource = _rows;
        _rowsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
        _rowsTimer.Tick += (_, _) =>
        {
            _rowsTimer.Stop();
            RebuildRows();
        };
        FilterBox.ItemsSource = Filters;
        FilterBox.SelectedIndex = 0;
        Repo.Changed += UpdateState;

        // While the folder is read, games appear one by one: the rows are rebuilt at most a few times a second.
        Repo.Groups.CollectionChanged += (_, _) =>
        {
            UpdateState(refilter: false);
            _rowsTimer.Stop();
            _rowsTimer.Start();
        };
        UpdateState();
    }

    private static RepositoryService Repo => AppState.Current.Repository;

    private RepositoryGroupViewModel? Selected => DetailsPanel.DataContext as RepositoryGroupViewModel;

    /// <summary>Called when the tab is opened: reads the folder the first time.</summary>
    public void OnShown()
    {
        Repo.UpdateInLibrary();
        UpdateState();
        if (Repo.Folder is not null && !Repo.WasRefreshed && !Repo.IsRefreshing)
        {
            _ = RefreshAsync();
        }
    }

    private async Task RefreshAsync()
    {
        RefreshButton.IsEnabled = false;
        try
        {
            await Repo.RefreshAsync();
        }
        finally
        {
            RefreshButton.IsEnabled = true;
            UpdateState();
        }
    }

    private bool Matches(RepositoryGroupViewModel g)
    {
        if (_search.Length > 0 && !g.Matches(_search))
        {
            return false;
        }

        return FilterBox?.SelectedIndex switch
        {
            1 => !g.InLibrary,
            2 => g.InLibrary,
            3 => g.AnyReady,
            4 => g.AnyNeedsInstall,
            5 => g.NoneCanBeAdded,
            6 => !g.IsRecognised,
            _ => true,
        };
    }

    private void UpdateState() => UpdateState(refilter: true);

    private void UpdateState(bool refilter)
    {
        if (!IsInitialized)
        {
            return;
        }

        var folder = Repo.Folder;
        var hasFolder = folder is not null;
        EmptyState.Visibility = hasFolder ? Visibility.Collapsed : Visibility.Visible;
        RepoRows.Visibility = hasFolder ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.IsEnabled = FilterBox.IsEnabled = hasFolder;
        RefreshButton.IsEnabled = hasFolder && !Repo.IsRefreshing;
        if (!hasFolder)
        {
            FolderText.Text = "No folder chosen yet";
            NothingText.Visibility = Visibility.Collapsed;
            CloseDetails();
            return;
        }

        var total = Repo.Groups.Count;
        var files = Repo.Items.Count;
        var inLibrary = Repo.Groups.Count(g => g.InLibrary);
        FolderText.Text = total == 0
            ? folder!
            : $"{folder}  ·  {total} games" + (files > total ? $" ({files} versions)" : string.Empty) + $"  ·  {inLibrary} in your library";

        if (refilter)
        {
            _view.Refresh();
            RebuildRows();
        }

        var shown = _view.Cast<object>().Any();
        NothingText.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
        NothingText.Text = total == 0
            ? Repo.IsRefreshing
                ? "Reading the repository folder… The games appear here as they are found."
                : Repo.WasRefreshed
                    ? "No games were found in this folder. Games are recognised by their programs (.exe, .com, .bat), ZIP and 7z archives, CD images and floppy images."
                    : "Click Refresh to read the repository folder."
            : "No game matches the search or filter.";

        if (Selected is { } sel && !Repo.Groups.Contains(sel))
        {
            CloseDetails();
        }
    }

    private void OnRowsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && ColumnsFor(e.NewSize.Width) != _columns)
        {
            RebuildRows();
        }
    }

    private static int ColumnsFor(double width) => Math.Clamp((int)((width - 20) / CardStride), 1, RepositoryRow.MaxColumns);

    /// <summary>Splits the games that pass the search and filter into rows that fit the window's width.</summary>
    private void RebuildRows()
    {
        if (RepoRows.ActualWidth > 0)
        {
            _columns = ColumnsFor(RepoRows.ActualWidth);
        }

        var shown = _view.Cast<RepositoryGroupViewModel>().ToList();
        var count = (shown.Count + _columns - 1) / _columns;
        for (var r = 0; r < count; r++)
        {
            var cards = shown.GetRange(r * _columns, Math.Min(_columns, shown.Count - r * _columns));
            if (r < _rows.Count)
            {
                // Rows that did not change are kept, so the list does not jump while games are added.
                if (!_rows[r].SameCards(cards))
                {
                    _rows[r] = new RepositoryRow(cards);
                }
            }
            else
            {
                _rows.Add(new RepositoryRow(cards));
            }
        }

        while (_rows.Count > count)
        {
            _rows.RemoveAt(_rows.Count - 1);
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _search = SearchBox.Text.Trim();
        UpdateState();
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => UpdateState();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void OnChooseFolder(object sender, RoutedEventArgs e)
    {
        var folder = Prompts.PickFolder(Window.GetWindow(this), "Choose the folder that holds your game collection", Repo.Folder);
        if (folder is null)
        {
            return;
        }

        CloseDetails();
        Repo.SetFolder(folder);
        UpdateState();
        await RefreshAsync();
    }

    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: RepositoryGroupViewModel g })
        {
            ShowDetails(g);
        }
    }

    private void ShowDetails(RepositoryGroupViewModel g)
    {
        DetailsPanel.DataContext = g;
        DetailsPanel.Visibility = Visibility.Visible;
    }

    private void OnCardRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: RepositoryGroupViewModel g } element)
        {
            return;
        }

        e.Handled = true;
        var menu = new ContextMenu();
        if (g.OnlyAddable is { } addable && !g.HasSeveralVersions)
        {
            menu.Items.Add(Item(addable.AddButtonText, SymbolRegular.Add24, async () => await AddAsync(addable)));
        }

        menu.Items.Add(Item(g.HasSeveralVersions ? $"Show the {g.Count} versions" : "Show details", SymbolRegular.Info24, () => ShowDetails(g)));
        if (g.Versions.FirstOrDefault(v => v.InLibrary) is { } inLibrary)
        {
            menu.Items.Add(Item("Show in library", SymbolRegular.Library24, () => ShowInLibrary(inLibrary)));
        }

        if (!g.HasSeveralVersions)
        {
            menu.Items.Add(Item("Open location", SymbolRegular.FolderOpen24, () => OpenLocation(g.Versions[0])));
        }

        menu.Items.Add(new Separator());
        if (g.HasSeveralVersions)
        {
            var delete = new MenuItem { Header = "Delete from repository folder", Icon = new SymbolIcon { Symbol = SymbolRegular.Delete24 } };
            delete.Items.Add(Item($"All {g.Count} versions", SymbolRegular.Delete24, async () => await DeleteAsync(g.Versions.ToList())));
            delete.Items.Add(new Separator());
            foreach (var v in g.Versions)
            {
                delete.Items.Add(Item(v.VersionName, SymbolRegular.Document24, async () => await DeleteAsync(new[] { v })));
            }

            menu.Items.Add(delete);
        }
        else
        {
            menu.Items.Add(Item("Delete from repository folder", SymbolRegular.Delete24, async () => await DeleteAsync(g.Versions.ToList())));
        }

        menu.Items.Add(Item("Download cover and details again", SymbolRegular.ArrowDownload24, async () =>
        {
            foreach (var v in g.Versions)
            {
                Repo.ResetInfo(v);
            }

            await RefreshAsync();
        }));
        menu.PlacementTarget = element;
        menu.IsOpen = true;
    }

    private async Task DeleteAsync(IReadOnlyList<RepositoryItemViewModel> versions)
    {
        if (await GameActions.DeleteFromRepositoryAsync(versions))
        {
            UpdateState();
        }
    }

    private static MenuItem Item(string header, SymbolRegular icon, Action action)
    {
        var item = new MenuItem { Header = header, Icon = new SymbolIcon { Symbol = icon } };
        item.Click += (_, _) => action();
        return item;
    }

    private async void OnAddVersion(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: RepositoryItemViewModel vm })
        {
            await AddAsync(vm);
        }
    }

    private async Task AddAsync(RepositoryItemViewModel vm)
    {
        var owner = Window.GetWindow(this);
        if (owner is null)
        {
            return;
        }

        await GameActions.AddFromRepositoryAsync(owner, vm);
        UpdateState();
    }

    private void OnShowVersionInLibrary(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: RepositoryItemViewModel vm })
        {
            ShowInLibrary(vm);
        }
    }

    private static void ShowInLibrary(RepositoryItemViewModel vm)
    {
        var entry = new CollectionEntry(vm.Model.Path, vm.Model.Kind);
        var game = AppState.Current.Games.FirstOrDefault(g => CollectionScanner.IsInLibrary(entry, new[] { g.Model }));
        MainWindow.Instance?.ShowLibrary(game);
    }

    private void OnOpenVersion(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: RepositoryItemViewModel vm })
        {
            OpenLocation(vm);
        }
    }

    private static void OpenLocation(RepositoryItemViewModel vm)
    {
        var path = vm.Model.Path;
        if (File.Exists(path))
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                GameActions.OpenFolder(Path.GetDirectoryName(path));
            }
        }
        else
        {
            GameActions.OpenFolder(path);
        }
    }

    private void OnMoreInfo(object sender, RoutedEventArgs e)
    {
        if (Selected?.InfoUrl is { } url)
        {
            GameActions.OpenUrl(url);
        }
    }

    private void OnCloseDetails(object sender, RoutedEventArgs e) => CloseDetails();

    private void CloseDetails()
    {
        DetailsPanel.Visibility = Visibility.Collapsed;
        DetailsPanel.DataContext = null;
    }
}
