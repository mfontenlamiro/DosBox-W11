using System.Windows;
using System.Windows.Threading;
using DosBoxW11.App.Services;
using DosBoxW11.Core.Metadata;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Dialogs;

/// <summary>Lets the user pick the right game from the DOS game database.</summary>
public partial class IdentifyGameWindow : FluentWindow
{
    private readonly DosGameDatabase _db;
    private readonly IReadOnlyList<GameMatch> _suggestions;
    private readonly DispatcherTimer _searchTimer;

    /// <param name="db">The game database.</param>
    /// <param name="suggestions">Matches found by identifying the game's files (shown first).</param>
    /// <param name="query">Initial search text, usually the current title.</param>
    /// <param name="showDownloadOption">Show the "download artwork" check box (for games already in the library).</param>
    public IdentifyGameWindow(DosGameDatabase db, IReadOnlyList<GameMatch> suggestions, string query, bool showDownloadOption)
    {
        InitializeComponent();
        _db = db;
        _suggestions = suggestions;
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            RunSearch();
        };

        DownloadBox.Visibility = showDownloadOption ? Visibility.Visible : Visibility.Collapsed;
        Message.Text = suggestions.Count > 0
            ? "These games match the files or the name. Pick the right one, or search for another."
            : "Search for the game by name.";

        SearchBox.TextChanged -= OnSearchChanged;
        SearchBox.Text = query;
        SearchBox.TextChanged += OnSearchChanged;
        ShowResults(suggestions.Count > 0 ? suggestions : _db.Search(query));
        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        };
    }

    public GameMatch? Selected { get; private set; }

    public bool DownloadInfo => DownloadBox.IsChecked == true;

    private void ShowResults(IReadOnlyList<GameMatch> results)
    {
        ResultList.ItemsSource = results;
        ResultList.SelectedIndex = results.Count > 0 ? 0 : -1;
        EmptyText.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSearchChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void RunSearch()
    {
        var query = SearchBox.Text.Trim();
        if (query.Length == 0)
        {
            ShowResults(_suggestions);
            return;
        }

        // Keep file matches on top when they fit the search.
        var results = _db.Search(query).ToList();
        var normalized = DosGameDatabase.NormalizeTitle(query);
        var fileMatches = _suggestions.Where(s => s.Kind != MatchKind.Title && DosGameDatabase.NormalizeTitle(s.Name).Contains(normalized, StringComparison.Ordinal)).ToList();
        results.RemoveAll(r => fileMatches.Any(f => f.Name == r.Name));
        ShowResults(fileMatches.Concat(results).ToList());
    }

    private void OnDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => OnOk(sender, e);

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (ResultList.SelectedItem is not GameMatch match)
        {
            return;
        }

        Selected = match;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
