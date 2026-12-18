using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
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

    private readonly ICollectionView _view;
    private string _search = string.Empty;

    public RepositoryPage()
    {
        InitializeComponent();
        _view = CollectionViewSource.GetDefaultView(Repo.Items);
        _view.Filter = o => o is RepositoryItemViewModel vm && Matches(vm);
        RepoGrid.ItemsSource = _view;
        FilterBox.ItemsSource = Filters;
        FilterBox.SelectedIndex = 0;
        Repo.Changed += UpdateState;

        // While the folder is read, games appear one by one: only the counts change, the view filters new items itself.
        Repo.Items.CollectionChanged += (_, _) => UpdateState(refilter: false);
        UpdateState();
    }

    private static RepositoryService Repo => AppState.Current.Repository;

    private RepositoryItemViewModel? Selected => DetailsPanel.DataContext as RepositoryItemViewModel;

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

    private bool Matches(RepositoryItemViewModel vm)
    {
        if (_search.Length > 0 && !vm.Matches(_search))
        {
            return false;
        }

        return FilterBox?.SelectedIndex switch
        {
            1 => !vm.InLibrary,
            2 => vm.InLibrary,
            3 => vm.Model.Outcome == ImportOutcome.Ready,
            4 => vm.Model.Outcome == ImportOutcome.NeedsInstall,
            5 => vm.Model.Outcome is ImportOutcome.NoProgram or ImportOutcome.WindowsOnly,
            6 => !vm.IsRecognised,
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
        GridScroll.Visibility = hasFolder ? Visibility.Visible : Visibility.Collapsed;
        SearchBox.IsEnabled = FilterBox.IsEnabled = hasFolder;
        RefreshButton.IsEnabled = hasFolder && !Repo.IsRefreshing;
        if (!hasFolder)
        {
            FolderText.Text = "No folder chosen yet";
            NothingText.Visibility = Visibility.Collapsed;
            CloseDetails();
            return;
        }

        var total = Repo.Items.Count;
        var inLibrary = Repo.Items.Count(i => i.InLibrary);
        FolderText.Text = total == 0
            ? folder!
            : $"{folder}  ·  {total} games  ·  {inLibrary} in your library";

        if (refilter)
        {
            _view.Refresh();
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

        if (Selected is { } sel && !Repo.Items.Contains(sel))
        {
            CloseDetails();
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
        if (sender is FrameworkElement { Tag: RepositoryItemViewModel vm })
        {
            DetailsPanel.DataContext = vm;
            DetailsPanel.Visibility = Visibility.Visible;
        }
    }

    private void OnCardRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: RepositoryItemViewModel vm } element)
        {
            return;
        }

        e.Handled = true;
        var menu = new ContextMenu();
        if (vm.CanAdd)
        {
            menu.Items.Add(Item(vm.AddButtonText, SymbolRegular.Add24, async () => await AddAsync(vm)));
        }

        if (vm.InLibrary)
        {
            menu.Items.Add(Item("Show in library", SymbolRegular.Library24, () => ShowInLibrary(vm)));
        }

        menu.Items.Add(Item("Show details", SymbolRegular.Info24, () =>
        {
            DetailsPanel.DataContext = vm;
            DetailsPanel.Visibility = Visibility.Visible;
        }));
        menu.Items.Add(Item("Open location", SymbolRegular.FolderOpen24, () => OpenLocation(vm)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Download cover and details again", SymbolRegular.ArrowDownload24, async () =>
        {
            Repo.ResetInfo(vm);
            await RefreshAsync();
        }));
        menu.PlacementTarget = element;
        menu.IsOpen = true;
    }

    private static MenuItem Item(string header, SymbolRegular icon, Action action)
    {
        var item = new MenuItem { Header = header, Icon = new SymbolIcon { Symbol = icon } };
        item.Click += (_, _) => action();
        return item;
    }

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        if (Selected is { } vm)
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

    private void OnShowInLibrary(object sender, RoutedEventArgs e)
    {
        if (Selected is { } vm)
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

    private void OnOpenLocation(object sender, RoutedEventArgs e)
    {
        if (Selected is { } vm)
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
        if (Selected?.Model.InfoUrl is { } url)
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
