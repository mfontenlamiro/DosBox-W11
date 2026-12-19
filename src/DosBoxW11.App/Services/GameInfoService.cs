using System.IO;
using System.Net.Http;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;

namespace DosBoxW11.App.Services;

/// <summary>
/// Identifies games with the DOS game database and downloads their artwork and descriptions.
/// The database ships with the launcher (gamedb\DOS.dat) and is refreshed from the internet monthly.
/// </summary>
public sealed class GameInfoService
{
    private static readonly TimeSpan RefreshAge = TimeSpan.FromDays(30);
    private static readonly HttpClient Http = GameInfoClient.CreateHttpClient();

    private readonly AppState _state;
    private readonly GameInfoClient _client = new(Http);
    private readonly SemaphoreSlim _downloadLock = new(2);

    // Repository games are looked up a few at a time; each one writes only its own files.
    private readonly SemaphoreSlim _repositoryLock = new(4);
    private Task<DosGameDatabase?>? _database;

    public GameInfoService(AppState state)
    {
        _state = state;
    }

    private string BundledFile => Path.Combine(_state.AppDirectory, "gamedb", "DOS.dat");

    private string DownloadedFile => _state.Paths.GameDbFile;

    /// <summary>The game database, loaded once in the background. Null when it is not available.</summary>
    public async Task<DosGameDatabase?> GetDatabaseAsync()
    {
        var db = await (_database ??= Task.Run(LoadDatabaseAsync));
        if (db is null)
        {
            _database = null; // try again next time (for example once the internet is back)
        }

        return db;
    }

    /// <summary>True when the database is already loaded (no waiting needed).</summary>
    public bool IsDatabaseReady => _database is { IsCompletedSuccessfully: true, Result: not null };

    private async Task<DosGameDatabase?> LoadDatabaseAsync()
    {
        var downloaded = File.Exists(DownloadedFile) ? new FileInfo(DownloadedFile) : null;
        var bundled = File.Exists(BundledFile) ? new FileInfo(BundledFile) : null;
        var newest = new[] { downloaded, bundled }.Where(f => f is not null).OrderByDescending(f => f!.LastWriteTimeUtc).FirstOrDefault();

        if (newest is null || DateTime.UtcNow - newest.LastWriteTimeUtc > RefreshAge)
        {
            if (_state.Settings.DownloadGameInfo && await DownloadDatabaseAsync())
            {
                newest = new FileInfo(DownloadedFile);
            }
        }

        if (newest is null)
        {
            return null;
        }

        try
        {
            return DosGameDatabase.Load(newest.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log("Could not read the game database: " + ex.Message);
            return null;
        }
    }

    private async Task<bool> DownloadDatabaseAsync()
    {
        try
        {
            using var response = await Http.GetAsync(DosGameDatabase.DownloadUrl);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var text = await response.Content.ReadAsStringAsync();
            if (!text.Contains("game (", StringComparison.Ordinal))
            {
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(DownloadedFile)!);
            var temp = DownloadedFile + ".tmp";
            await File.WriteAllTextAsync(temp, text);
            File.Move(temp, DownloadedFile, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
        {
            Log("Could not download the game database: " + ex.Message);
            return false;
        }
    }

    public async Task<IdentifyResult> IdentifyAsync(ImportAnalysis analysis)
    {
        var db = await GetDatabaseAsync();
        return db is null ? IdentifyResult.None : await Task.Run(() => GameIdentifier.Identify(db, analysis));
    }

    public async Task<IdentifyResult> IdentifyAsync(GameViewModel game)
    {
        var db = await GetDatabaseAsync();
        return db is null ? IdentifyResult.None : await Task.Run(() => GameIdentifier.Identify(db, game.Model));
    }

    /// <summary>
    /// Downloads cover art, a banner and the description for an identified game. Existing artwork is kept
    /// unless <paramref name="replaceArt"/> is true. Returns a short summary of what was found, or null.
    /// </summary>
    public async Task<string?> DownloadInfoAsync(GameViewModel vm, bool replaceArt, CancellationToken ct = default)
    {
        var game = vm.Model;
        var found = new List<string>();
        await _downloadLock.WaitAsync(ct);
        try
        {
            var temp = Path.Combine(Path.GetTempPath(), "DOSBoxW11-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                string? newCover = null, newHero = null;
                if (replaceArt || vm.CoverPath is null)
                {
                    newCover = await DownloadArtAsync(game.DatabaseName, game.Title, game.Year, ArtworkKind.Boxart, Path.Combine(temp, "cover.png"), ct);
                }

                if (replaceArt || game.HeroImage is null || !File.Exists(game.HeroImage))
                {
                    newHero = await DownloadArtAsync(game.DatabaseName, game.Title, game.Year, ArtworkKind.Snap, Path.Combine(temp, "hero.png"), ct)
                        ?? await DownloadArtAsync(game.DatabaseName, game.Title, game.Year, ArtworkKind.Title, Path.Combine(temp, "hero.png"), ct);
                }

                var mainTitle = DosGameDatabase.MainTitle(game.Title);
                var wiki = await _client.GetWikipediaInfoAsync(game.Title, game.Year, ct)
                    ?? (mainTitle != game.Title ? await _client.GetWikipediaInfoAsync(mainTitle, game.Year, ct) : null);
                if (wiki is not null)
                {
                    game.Description = wiki.Description;
                    game.InfoUrl = wiki.PageUrl;
                    if (wiki.Developer is not null)
                    {
                        game.Developer = wiki.Developer;
                    }

                    game.Publisher = wiki.Publisher ?? game.Publisher;
                    game.Genre ??= wiki.Genre;
                    game.Year ??= wiki.Year;
                    found.Add("description");

                    if (newCover is null && wiki.ImageUrl is not null && (replaceArt || vm.CoverPath is null))
                    {
                        var ext = Path.GetExtension(new Uri(wiki.ImageUrl).AbsolutePath);
                        newCover = await _client.DownloadImageAsync(wiki.ImageUrl, Path.Combine(temp, "cover" + (ext.Length is > 1 and <= 5 ? ext : ".png")), ct);
                    }
                }

                // No box: the title screen (or a screenshot) is better than an empty cover.
                if (newCover is null && (replaceArt || vm.CoverPath is null))
                {
                    newCover = await DownloadArtAsync(game.DatabaseName, game.Title, game.Year, ArtworkKind.Title, Path.Combine(temp, "cover-title.png"), ct)
                        ?? await DownloadArtAsync(game.DatabaseName, game.Title, game.Year, ArtworkKind.Snap, Path.Combine(temp, "cover-snap.png"), ct);
                }

                await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (newCover is not null)
                    {
                        game.CoverImage = GameActions.StoreImage(newCover, game.Id, "cover");
                        found.Insert(0, "cover art");
                    }

                    if (newHero is not null)
                    {
                        game.HeroImage = GameActions.StoreImage(newHero, game.Id, "hero");
                        found.Insert(found.Count > 0 && found[0] == "cover art" ? 1 : 0, "banner");
                    }

                    game.InfoCheckedUtc = DateTime.UtcNow;
                    _state.SaveLibrary();
                    vm.Refresh();
                });
            }
            finally
            {
                try
                {
                    Directory.Delete(temp, recursive: true);
                }
                catch (IOException)
                {
                }
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            Log($"Could not download information for {game.Title}: {ex.Message}");
            return null;
        }
        finally
        {
            _downloadLock.Release();
        }

        return found.Count == 0 ? null : string.Join(", ", found);
    }

    /// <summary>
    /// Downloads cover art, a banner and the description of a game in the repository. Runs off the UI thread
    /// and only changes <paramref name="item"/>; returns true if anything was found.
    /// </summary>
    public async Task<bool> DownloadInfoAsync(Core.Models.RepositoryItem item, CancellationToken ct = default)
    {
        await _repositoryLock.WaitAsync(ct);
        var temp = Path.Combine(Path.GetTempPath(), "DOSBoxW11-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            var found = false;
            string? cover = null, hero = null;
            if (item.CoverImage is null || !File.Exists(item.CoverImage))
            {
                cover = await DownloadArtAsync(item.DatabaseName, item.Title, item.Year, ArtworkKind.Boxart, Path.Combine(temp, "cover.png"), ct);
            }

            if (item.HeroImage is null || !File.Exists(item.HeroImage))
            {
                hero = await DownloadArtAsync(item.DatabaseName, item.Title, item.Year, ArtworkKind.Snap, Path.Combine(temp, "hero.png"), ct)
                    ?? await DownloadArtAsync(item.DatabaseName, item.Title, item.Year, ArtworkKind.Title, Path.Combine(temp, "hero.png"), ct);
            }

            var mainTitle = DosGameDatabase.MainTitle(item.Title);
            var wiki = await _client.GetWikipediaInfoAsync(item.Title, item.Year, ct)
                ?? (mainTitle != item.Title ? await _client.GetWikipediaInfoAsync(mainTitle, item.Year, ct) : null);
            if (wiki is not null)
            {
                item.Description = wiki.Description;
                item.InfoUrl = wiki.PageUrl;
                item.Developer = wiki.Developer ?? item.Developer;
                item.Publisher = wiki.Publisher ?? item.Publisher;
                item.Genre ??= wiki.Genre;
                item.Year ??= wiki.Year;
                found = true;
                if (cover is null && item.CoverImage is null && wiki.ImageUrl is not null)
                {
                    var ext = Path.GetExtension(new Uri(wiki.ImageUrl).AbsolutePath);
                    cover = await _client.DownloadImageAsync(wiki.ImageUrl, Path.Combine(temp, "cover" + (ext.Length is > 1 and <= 5 ? ext : ".png")), ct);
                }
            }

            // No box: the title screen (or a screenshot) is better than an empty cover.
            if (cover is null && (item.CoverImage is null || !File.Exists(item.CoverImage)))
            {
                cover = await DownloadArtAsync(item.DatabaseName, item.Title, item.Year, ArtworkKind.Title, Path.Combine(temp, "cover-title.png"), ct)
                    ?? await DownloadArtAsync(item.DatabaseName, item.Title, item.Year, ArtworkKind.Snap, Path.Combine(temp, "cover-snap.png"), ct);
            }

            Directory.CreateDirectory(_state.Paths.RepositoryArtDir);
            if (cover is not null)
            {
                item.CoverImage = KeepArt(cover, item.Id, "cover");
                found = true;
            }

            if (hero is not null)
            {
                item.HeroImage = KeepArt(hero, item.Id, "hero");
                found = true;
            }

            item.InfoCheckedUtc = DateTime.UtcNow;
            return found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            Log($"Could not download information for {item.Title}: {ex.Message}");
            return false;
        }
        finally
        {
            _repositoryLock.Release();
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Downloads one kind of artwork for a game: found in the list of available images by database name or
    /// title, or (when the list can't be loaded) by trying the database name directly.
    /// </summary>
    private async Task<string?> DownloadArtAsync(string? databaseName, string title, int? year, ArtworkKind kind, string destination, CancellationToken ct)
    {
        var index = await GetThumbnailIndexAsync(ct);
        if (index is not null)
        {
            return index.Find(kind, databaseName, title, year) is { } file
                ? await _client.DownloadArtworkFileAsync(kind, file, destination, ct)
                : null;
        }

        return databaseName is null ? null : await _client.DownloadArtworkAsync(databaseName, year, kind, destination, ct);
    }

    private Task<ThumbnailIndex?>? _thumbnails;
    private DateTime _thumbnailsFailedUtc;
    private readonly object _thumbnailsGate = new();

    private string ThumbnailListFile => Path.Combine(Path.GetDirectoryName(DownloadedFile)!, "thumbnails.txt");

    /// <summary>The list of available artwork, kept on disk and refreshed monthly. Null when unavailable.</summary>
    public async Task<ThumbnailIndex?> GetThumbnailIndexAsync(CancellationToken ct = default)
    {
        Task<ThumbnailIndex?>? task;
        lock (_thumbnailsGate)
        {
            if (_thumbnails is null && DateTime.UtcNow - _thumbnailsFailedUtc > TimeSpan.FromMinutes(10))
            {
                _thumbnails = Task.Run(LoadThumbnailIndexAsync);
            }

            task = _thumbnails;
        }

        var index = task is null ? null : await task.WaitAsync(ct);
        if (index is null && task is { IsCompleted: true })
        {
            lock (_thumbnailsGate)
            {
                if (ReferenceEquals(_thumbnails, task))
                {
                    _thumbnails = null; // try again a bit later
                    _thumbnailsFailedUtc = DateTime.UtcNow;
                }
            }
        }

        return index;
    }

    private async Task<ThumbnailIndex?> LoadThumbnailIndexAsync()
    {
        var file = ThumbnailListFile;
        var cached = File.Exists(file) ? new FileInfo(file) : null;
        if (cached is null || DateTime.UtcNow - cached.LastWriteTimeUtc > RefreshAge)
        {
            var paths = await _client.GetThumbnailPathsAsync();
            if (paths is not null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    await File.WriteAllLinesAsync(file + ".tmp", paths);
                    File.Move(file + ".tmp", file, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log("Could not save the artwork list: " + ex.Message);
                }

                return ThumbnailIndex.Parse(paths);
            }

            Log("Could not download the list of available artwork.");
        }

        try
        {
            return cached is null ? null : ThumbnailIndex.Parse(await File.ReadAllLinesAsync(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string KeepArt(string file, string id, string kind)
    {
        var target = Path.Combine(_state.Paths.RepositoryArtDir, $"{id}-{kind}{Path.GetExtension(file).ToLowerInvariant()}");
        File.Copy(file, target, overwrite: true);
        return target;
    }

    /// <summary>
    /// Identifies every game that has never been looked up (for example games added before this feature
    /// existed) and downloads its information. Only confident matches are applied.
    /// </summary>
    public async Task<int> IdentifyLibraryAsync(bool onlyNew, CancellationToken ct = default, IProgress<string>? progress = null)
    {
        progress?.Report("Loading the DOS game database…");
        if (await GetDatabaseAsync() is null)
        {
            return 0;
        }

        var updated = 0;
        var todo = _state.Games.Where(g => !onlyNew || g.Model.InfoCheckedUtc is null).ToList();
        for (var i = 0; i < todo.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var vm = todo[i];
            var game = vm.Model;
            progress?.Report($"Recognising games {i + 1} of {todo.Count}: {game.Title}");

            if (game.DatabaseName is null)
            {
                var result = await IdentifyAsync(vm);
                if (result.Confident is { } match)
                {
                    GameIdentifier.Apply(game, match);
                    vm.Refresh();
                }
            }

            // Games that were not recognised can still be found by their title.
            if (await DownloadInfoAsync(vm, replaceArt: false, ct) is not null)
            {
                updated++;
            }
        }

        _state.SaveLibrary();
        if (updated > 0)
        {
            _state.SortGames();
        }

        return updated;
    }

    private void Log(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(_state.Paths.LogsDir, "launcher.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }
}
