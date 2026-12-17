using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using DosBoxW11.App.ViewModels;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Dialogs;

/// <summary>A game in the "remove several games" list.</summary>
public sealed class RemoveGameItem : INotifyPropertyChanged
{
    private bool _include;

    public RemoveGameItem(GameViewModel game, bool include)
    {
        Game = game;
        _include = include;
        var parts = new List<string> { game.StatusText };
        if (game.Model.Year is { } year)
        {
            parts.Add(year.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(game.Model.GameFolder))
        {
            parts.Add(game.Model.GameFolder);
        }

        Detail = string.Join("  ·  ", parts);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public GameViewModel Game { get; }

    public string Detail { get; }

    public bool Include
    {
        get => _include;
        set
        {
            if (_include != value)
            {
                _include = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Include)));
            }
        }
    }
}

/// <summary>Lets the user tick several games and remove them at once, optionally deleting their files.</summary>
public partial class RemoveGamesWindow : FluentWindow
{
    private readonly List<RemoveGameItem> _items;
    private readonly ListCollectionView _view;

    public RemoveGamesWindow(IEnumerable<GameViewModel> games, GameViewModel? preselected = null)
    {
        InitializeComponent();
        _items = games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new RemoveGameItem(g, ReferenceEquals(g, preselected)))
            .ToList();
        foreach (var item in _items)
        {
            item.PropertyChanged += (_, _) => Update();
        }

        _view = new ListCollectionView(_items) { Filter = Matches };
        GameList.ItemsSource = _view;
        FilterBox.SelectedIndex = 0;
        Update();
        Loaded += (_, _) => SearchBox.Focus();
    }

    public IReadOnlyList<GameViewModel> Selected => _items.Where(i => i.Include).Select(i => i.Game).ToList();

    public bool DeleteGameFiles => DeleteGameBox.IsChecked == true;

    public bool DeleteOriginals => DeleteOriginalsBox.IsChecked == true;

    private bool Matches(object o)
    {
        if (o is not RemoveGameItem item)
        {
            return false;
        }

        var search = SearchBox?.Text?.Trim();
        if (!string.IsNullOrEmpty(search) && !item.Game.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase))
        {
            return false;
        }

        var g = item.Game;
        return (FilterBox?.SelectedIndex ?? 0) switch
        {
            1 => g.IsInstalled,
            2 => g.NeedsInstall,
            3 => g.ManualInstallNeeded,
            4 => g.IsWindowsGame,
            5 => item.Include,
            _ => true,
        };
    }

    private void Update()
    {
        var n = _items.Count(i => i.Include);
        var deleting = DeleteGameBox.IsChecked == true || DeleteOriginalsBox.IsChecked == true;
        CountText.Text = $"{n} of {_items.Count} games ticked";
        RemoveButton.Content = n == 0 ? "Remove games"
            : (n == 1 ? "Remove 1 game" : $"Remove {n} games") + (deleting ? " and delete files" : string.Empty);
        RemoveButton.Appearance = deleting ? ControlAppearance.Danger : ControlAppearance.Primary;
        RemoveButton.IsEnabled = n > 0;
    }

    private void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => _view?.Refresh();

    private void OnFilterChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => _view?.Refresh();

    private void OnDeleteChanged(object sender, RoutedEventArgs e)
    {
        if (_view is not null)
        {
            Update();
        }
    }

    private void OnSelectAll(object sender, RoutedEventArgs e) => SetShown(true);

    private void OnSelectNone(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items)
        {
            item.Include = false;
        }
    }

    private void SetShown(bool include)
    {
        foreach (var item in _view.Cast<RemoveGameItem>().ToList())
        {
            item.Include = include;
        }
    }

    private void OnRemove(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
