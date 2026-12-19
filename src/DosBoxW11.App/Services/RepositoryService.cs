using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;

namespace DosBoxW11.App.Services;

/// <summary>
/// The Repository tab's data: the games in the repository folder with their covers and details. What was
/// found is kept in repository.json, so opening the tab again is instant and only new or changed games
/// are read again.
/// </summary>
public sealed class RepositoryService
{
    private readonly AppState _state;
    private RepositoryData _data;
    private Task? _refresh;

    public RepositoryService(AppState state)
    {
        _state = state;
        _data = state.Store.LoadRepository();
        if (!SameFolder(_data.Folder, Folder))
        {
            _data = new RepositoryData { Folder = Folder, InfoVersion = RepositoryData.CurrentInfoVersion };
        }

        // Artwork is now also found by title and from title screens: look again for games that have none.
        if (_data.InfoVersion < RepositoryData.CurrentInfoVersion)
        {
            foreach (var item in _data.Items.Where(i => i.CoverImage is null || i.Description is null))
            {
                item.InfoCheckedUtc = null;
            }

            _data.InfoVersion = RepositoryData.CurrentInfoVersion;
        }

        Items.CollectionChanged += OnItemsChanged;
        foreach (var item in _data.Items.OrderBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            Items.Add(new RepositoryItemViewModel(item));
        }

        UpdateInLibrary();
        state.Games.CollectionChanged += (_, _) => UpdateInLibrary();
    }

    /// <summary>Raised on the UI thread when items were added, removed or changed by a refresh.</summary>
    public event Action? Changed;

    public ObservableCollection<RepositoryItemViewModel> Items { get; } = new();

    /// <summary>The games shown as covers: the versions of the same game are grouped under one cover.</summary>
    public ObservableCollection<RepositoryGroupViewModel> Groups { get; } = new();

    private readonly Dictionary<string, RepositoryGroupViewModel> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<RepositoryItemViewModel, RepositoryGroupViewModel> _groupOf = new();

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            Groups.Clear();
            _groups.Clear();
            _groupOf.Clear();
            return;
        }

        foreach (RepositoryItemViewModel old in e.OldItems ?? Array.Empty<RepositoryItemViewModel>())
        {
            Unplace(old);
        }

        foreach (RepositoryItemViewModel added in e.NewItems ?? Array.Empty<RepositoryItemViewModel>())
        {
            Place(added);
        }
    }

    /// <summary>Puts an item under the cover of its game (again, after its title may have changed).</summary>
    private void Place(RepositoryItemViewModel vm)
    {
        var key = RepositoryGroupViewModel.KeyFor(vm);
        if (_groupOf.TryGetValue(vm, out var current))
        {
            if (current.Key == key)
            {
                current.Refresh();
                return;
            }

            Unplace(vm);
        }

        if (!_groups.TryGetValue(key, out var group))
        {
            group = new RepositoryGroupViewModel(key);
            _groups[key] = group;
            var index = 0;
            while (index < Groups.Count && string.Compare(Groups[index].Title, vm.Title, StringComparison.CurrentCultureIgnoreCase) < 0)
            {
                index++;
            }

            group.Versions.Add(vm);
            Groups.Insert(index, group);
        }
        else
        {
            group.Versions.Add(vm);
            group.Refresh();
        }

        _groupOf[vm] = group;
    }

    private void Unplace(RepositoryItemViewModel vm)
    {
        if (!_groupOf.Remove(vm, out var group))
        {
            return;
        }

        group.Versions.Remove(vm);
        if (group.Versions.Count == 0)
        {
            _groups.Remove(group.Key);
            Groups.Remove(group);
        }
        else
        {
            group.Refresh();
        }
    }

    /// <summary>Puts the covers in alphabetical order again (titles change when games are recognised).</summary>
    private void SortGroups()
    {
        var sorted = Groups.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            var at = Groups.IndexOf(sorted[i]);
            if (at != i)
            {
                Groups.Move(at, i);
            }
        }
    }

    /// <summary>The repository folder chosen in Settings, or null.</summary>
    public string? Folder => string.IsNullOrWhiteSpace(_state.Settings.RepositoryFolder) ? null : _state.Settings.RepositoryFolder;

    public bool IsRefreshing => _refresh is { IsCompleted: false };

    /// <summary>True once the folder was read at least once in this session.</summary>
    public bool WasRefreshed { get; private set; }

    /// <summary>Changes the repository folder; what was found in the old one is forgotten.</summary>
    public void SetFolder(string? folder)
    {
        _state.Settings.RepositoryFolder = string.IsNullOrWhiteSpace(folder) ? null : folder;
        _state.SaveSettings();
        _data = new RepositoryData { Folder = Folder, InfoVersion = RepositoryData.CurrentInfoVersion };
        Items.Clear();
        WasRefreshed = false;
        Save();
        Changed?.Invoke();
    }

    /// <summary>Marks the games that are already in the library.</summary>
    public void UpdateInLibrary()
    {
        var games = _state.Games.Select(g => g.Model).ToList();
        foreach (var vm in Items)
        {
            vm.InLibrary = CollectionScanner.IsInLibrary(new CollectionEntry(vm.Model.Path, vm.Model.Kind), games);
        }

        foreach (var group in Groups)
        {
            group.Refresh();
        }
    }

    /// <summary>
    /// Reads the folder again: new and changed games are analysed and recognised, games that are gone are
    /// dropped, then cover art and descriptions are downloaded for games that have none yet.
    /// </summary>
    public Task RefreshAsync()
    {
        if (IsRefreshing)
        {
            return _refresh!;
        }

        _refresh = RefreshCoreAsync();
        return _refresh;
    }

    private async Task RefreshCoreAsync()
    {
        var folder = Folder;
        if (folder is null)
        {
            return;
        }

        using var activity = Activity.Begin("Reading the repository…", canCancel: true);
        var ct = activity.Token;
        try
        {
            if (!Directory.Exists(folder))
            {
                MainWindow.Instance?.ShowToast($"The repository folder '{folder}' can't be found. Is the drive connected?");
                return;
            }

            var entries = await Task.Run(() => CollectionScanner.FindGames(folder, ct), ct);
            if (entries.Count == 0 && CollectionScanner.LooksLikeGame(folder))
            {
                entries = new[] { new CollectionEntry(folder, SourceKind.Folder) };
            }

            // Drop games that are no longer there.
            var paths = entries.Select(e => e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var gone in Items.Where(i => !paths.Contains(i.Model.Path)).ToList())
            {
                Items.Remove(gone);
            }

            var known = Items.ToDictionary(i => i.Model.Path, StringComparer.OrdinalIgnoreCase);
            var hadGames = known.Count > 0;
            var added = 0;
            var snapshot = known.ToDictionary(k => k.Key, k => k.Value.Model, StringComparer.OrdinalIgnoreCase);
            var todo = await Task.Run(
                () => entries.Where(e => !snapshot.TryGetValue(e.Path, out var m) || !Repository.IsCurrent(m)).ToList(),
                ct);

            if (todo.Count > 0)
            {
                activity.Report("Loading the DOS game database…");
                var db = await _state.Info.GetDatabaseAsync();
                var games = _state.Games.Select(g => g.Model).ToList();
                for (var i = 0; i < todo.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry = todo[i];
                    activity.Report($"Reading games {i + 1} of {todo.Count}: {entry.Name}");
                    var item = await Task.Run(() => Repository.Analyze(entry, db), ct);
                    if (known.TryGetValue(entry.Path, out var vm))
                    {
                        if (vm.Model.DatabaseName == item.DatabaseName)
                        {
                            // Same game: keep the artwork and description already downloaded.
                            item.CoverImage = vm.Model.CoverImage;
                            item.HeroImage = vm.Model.HeroImage;
                            item.Description = vm.Model.Description;
                            item.InfoUrl = vm.Model.InfoUrl;
                            item.InfoCheckedUtc = vm.Model.InfoCheckedUtc;
                        }

                        vm.Update(item);
                        Place(vm);
                    }
                    else
                    {
                        vm = new RepositoryItemViewModel(item);
                        Insert(vm);
                        added++;
                        known[entry.Path] = vm;
                    }

                    vm.InLibrary = CollectionScanner.IsInLibrary(entry, games);
                    if (i % 25 == 24)
                    {
                        Save();
                    }
                }
            }

            Save();
            SortGroups();
            WasRefreshed = true;
            Changed?.Invoke();
            if (hadGames && added > 0)
            {
                MainWindow.Instance?.ShowToast(added == 1 ? "1 new game was found in the repository." : $"{added} new games were found in the repository.");
            }

            if (_state.Settings.DownloadGameInfo)
            {
                await DownloadInfoAsync(activity, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            MainWindow.Instance?.ShowToast("The repository could not be read: " + ex.Message);
        }
        finally
        {
            Save();
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Downloads covers and descriptions, recognised games first, a few at a time. Each game is looked up
    /// once: what was found is saved every few seconds, so closing the launcher loses nothing and the next
    /// start goes on with the games still missing.
    /// </summary>
    private async Task DownloadInfoAsync(Activity activity, CancellationToken ct)
    {
        var todo = Items.Where(i => i.Model.InfoCheckedUtc is null)
            .OrderByDescending(i => i.IsRecognised)
            .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (todo.Count == 0)
        {
            return;
        }

        var total = Items.Count;
        var done = total - todo.Count;
        var next = 0;
        var lastSave = DateTime.UtcNow;

        // The workers continue on the UI thread between downloads, so the shared counters need no lock.
        async Task Worker()
        {
            while (next < todo.Count)
            {
                ct.ThrowIfCancellationRequested();
                var vm = todo[next++];
                activity.Report($"Downloading covers: {done} of {total} games done ({vm.Title})");
                var copy = Clone(vm.Model);
                try
                {
                    await Task.Run(() => _state.Info.DownloadInfoAsync(copy, ct), ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One game that fails must not stop the others; it is tried again next time.
                    Trace.WriteLine(ex);
                }

                if (Items.Contains(vm))
                {
                    vm.Update(copy);
                    Place(vm);
                }

                done++;
                if (DateTime.UtcNow - lastSave > TimeSpan.FromSeconds(3))
                {
                    lastSave = DateTime.UtcNow;
                    Save();
                }
            }
        }

        try
        {
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Worker()));
        }
        finally
        {
            Save();
        }
    }

    /// <summary>Forgets games whose files were deleted, with the artwork downloaded for them.</summary>
    public void Remove(IEnumerable<RepositoryItemViewModel> versions)
    {
        foreach (var vm in versions.ToList())
        {
            Items.Remove(vm);
            foreach (var art in new[] { vm.Model.CoverImage, vm.Model.HeroImage })
            {
                if (art is not null && art.StartsWith(_state.Paths.RepositoryArtDir, StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        File.Delete(art);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }

        Save();
        Changed?.Invoke();
    }

    /// <summary>Forgets the downloaded details so that they are looked for again.</summary>
    public void ResetInfo(RepositoryItemViewModel vm)
    {
        vm.Model.InfoCheckedUtc = null;
        vm.Refresh();
    }

    private void Insert(RepositoryItemViewModel vm)
    {
        var index = 0;
        while (index < Items.Count && string.Compare(Items[index].Title, vm.Title, StringComparison.CurrentCultureIgnoreCase) < 0)
        {
            index++;
        }

        Items.Insert(index, vm);
    }

    /// <summary>Writes what is known about the repository to repository.json, next to the launcher.</summary>
    public void Save()
    {
        try
        {
            _data.Folder = Folder;
            _data.Items = Items.Select(i => i.Model).ToList();
            _state.Store.SaveRepository(_data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine(ex);
        }
    }

    private static RepositoryItem Clone(RepositoryItem m) => new()
    {
        Id = m.Id,
        Path = m.Path,
        Kind = m.Kind,
        Size = m.Size,
        ModifiedUtc = m.ModifiedUtc,
        Title = m.Title,
        Year = m.Year,
        Genre = m.Genre,
        Developer = m.Developer,
        Publisher = m.Publisher,
        DatabaseName = m.DatabaseName,
        Description = m.Description,
        InfoUrl = m.InfoUrl,
        CoverImage = m.CoverImage,
        HeroImage = m.HeroImage,
        Outcome = m.Outcome,
        Note = m.Note,
        InfoCheckedUtc = m.InfoCheckedUtc,
    };

    private static bool SameFolder(string? a, string? b) =>
        string.Equals(a?.TrimEnd('\\', '/'), b?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
