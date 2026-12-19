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
    /// Downloads cover art, a banner and the description for a game of the library. Existing artwork is kept
    /// unless <paramref name="replaceArt"/> is true. Returns a short summary of what was found, or null.
    /// </summary>
    public async Task<string?> DownloadInfoAsync(GameViewModel vm, bool replaceArt, CancellationToken ct = default)
    {
        var game = vm.Model;
        var found = new List<string>();
        await _downloadLock.WaitAsync(ct);
        var temp = Path.Combine(Path.GetTempPath(), "DOSBoxW11-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(temp);
            var needCover = replaceArt || vm.CoverPath is null;
            var needHero = replaceArt || game.HeroImage is null || !File.Exists(game.HeroImage);
            var info = await FindAsync(game.DatabaseName, game.Title, game.Year, needCover, needHero, temp, ct);
            if (info.Description is not null)
            {
                game.Description = info.Description;
                game.InfoUrl = info.InfoUrl ?? game.InfoUrl;
                found.Add("description");
            }

            game.Developer = info.Developer ?? game.Developer;
            game.Publisher = info.Publisher ?? game.Publisher;
            game.Genre ??= info.Genre;
            game.Year ??= info.Year;

            await System.Windows.Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (info.Cover is not null)
                {
                    game.CoverImage = GameActions.StoreImage(info.Cover, game.Id, "cover");
                    found.Insert(0, "cover art");
                }

                if (info.Hero is not null)
                {
                    game.HeroImage = GameActions.StoreImage(info.Hero, game.Id, "hero");
                    found.Insert(found.Count > 0 && found[0] == "cover art" ? 1 : 0, "banner");
                }

                game.InfoCheckedUtc = DateTime.UtcNow;
                _state.SaveLibrary();
                vm.Refresh();
            });
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or UriFormatException)
        {
            Log($"Could not download information for {game.Title}: {ex.Message}");
            return null;
        }
        finally
        {
            _downloadLock.Release();
            TryDelete(temp);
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
            var needCover = item.CoverImage is null || !File.Exists(item.CoverImage);
            var needHero = item.HeroImage is null || !File.Exists(item.HeroImage);
            var info = await FindAsync(item.DatabaseName, item.Title, item.Year, needCover, needHero, temp, ct);
            var found = false;
            if (info.Description is not null)
            {
                item.Description = info.Description;
                item.InfoUrl = info.InfoUrl ?? item.InfoUrl;
                found = true;
            }

            item.Developer = info.Developer ?? item.Developer;
            item.Publisher = info.Publisher ?? item.Publisher;
            item.Genre ??= info.Genre;
            item.Year ??= info.Year;

            Directory.CreateDirectory(_state.Paths.RepositoryArtDir);
            if (info.Cover is not null)
            {
                item.CoverImage = KeepArt(info.Cover, item.Id, "cover");
                found = true;
            }

            if (info.Hero is not null)
            {
                item.HeroImage = KeepArt(info.Hero, item.Id, "hero");
                found = true;
            }

            item.InfoCheckedUtc = DateTime.UtcNow;
            return found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or UriFormatException)
        {
            Log($"Could not download information for {item.Title}: {ex.Message}");
            return false;
        }
        finally
        {
            _repositoryLock.Release();
            TryDelete(temp);
        }
    }

    /// <summary>What was found about a game: downloaded images (in a temporary folder) and details.</summary>
    private sealed class FoundInfo
    {
        public string? Cover { get; set; }

        public string? Hero { get; set; }

        public string? Description { get; set; }

        public string? InfoUrl { get; set; }

        public string? Developer { get; set; }

        public string? Publisher { get; set; }

        public string? Genre { get; set; }

        public int? Year { get; set; }
    }

    /// <summary>
    /// Looks for a game's cover, banner and details in every source, best first: the libretro collection,
    /// the LaunchBox Games Database, Wikipedia, Steam and GOG. When no box art exists anywhere, a title
    /// screen or a screenshot is used as the cover.
    /// </summary>
    private async Task<FoundInfo> FindAsync(string? databaseName, string title, int? year, bool needCover, bool needHero, string temp, CancellationToken ct)
    {
        var info = new FoundInfo();
        var name = 0;
        string File(string kind, string? url = null)
        {
            var ext = ".png";
            if (url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                var e = Path.GetExtension(uri.AbsolutePath);
                ext = e.Length is > 1 and <= 5 ? e : ".png";
            }

            return Path.Combine(temp, $"{kind}-{name++}{ext}");
        }

        async Task<string?> Image(string? url, string kind) =>
            string.IsNullOrEmpty(url) ? null : await _client.DownloadImageAsync(url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url : url, File(kind, url), ct);

        // 1. Box art from the libretro collection.
        if (needCover)
        {
            info.Cover = await DownloadArtAsync(databaseName, title, year, ArtworkKind.Boxart, File("cover"), ct);
        }

        // 2. The LaunchBox Games Database: box art, screenshots and a description for most DOS games.
        var launchBox = (await GetLaunchBoxAsync(ct))?.Find(title, year, databaseName);
        if (needCover && info.Cover is null && launchBox?.Cover is { } lbCover)
        {
            info.Cover = await Image(LaunchBoxIndex.ImageUrl(lbCover), "cover");
        }

        if (needHero)
        {
            info.Hero = await DownloadArtAsync(databaseName, title, year, ArtworkKind.Snap, File("hero"), ct)
                ?? (launchBox?.Screenshot is { } shot ? await Image(LaunchBoxIndex.ImageUrl(shot), "hero") : null)
                ?? await DownloadArtAsync(databaseName, title, year, ArtworkKind.Title, File("hero"), ct)
                ?? (launchBox?.TitleScreen is { } ts ? await Image(LaunchBoxIndex.ImageUrl(ts), "hero") : null);
        }

        // 3. Wikipedia: description and facts, and the box shown in the article.
        var mainTitle = DosGameDatabase.MainTitle(title);
        var wiki = await _client.GetWikipediaInfoAsync(title, year, ct)
            ?? (mainTitle != title ? await _client.GetWikipediaInfoAsync(mainTitle, year, ct) : null);
        if (wiki is not null)
        {
            info.Description = wiki.Description;
            info.InfoUrl = wiki.PageUrl;
            info.Developer = wiki.Developer;
            info.Publisher = wiki.Publisher;
            info.Genre = wiki.Genre;
            info.Year = wiki.Year;
            if (needCover && info.Cover is null)
            {
                info.Cover = await Image(wiki.ImageUrl, "cover");
            }
        }

        if (launchBox is not null)
        {
            if (info.Description is null && launchBox.Overview is not null)
            {
                info.Description = launchBox.Overview;
                info.InfoUrl = $"https://gamesdb.launchbox-app.com/games/details/{launchBox.Id}";
            }

            info.Developer ??= launchBox.Developer;
            info.Publisher ??= launchBox.Publisher;
            info.Genre ??= launchBox.MainGenre;
            info.Year ??= launchBox.Year;
        }

        // 4. Steam and GOG sell many DOS classics: their store art and description.
        if ((needCover && info.Cover is null) || (needHero && info.Hero is null) || info.Description is null)
        {
            var steam = await _client.FindSteamGameAsync(title, ct);
            if (steam is not null)
            {
                if (needCover && info.Cover is null)
                {
                    info.Cover = await Image(steam.CoverUrl, "cover");
                }

                if (needHero && info.Hero is null)
                {
                    info.Hero = await Image(steam.HeroUrl, "hero") ?? await Image(steam.HeaderUrl, "hero");
                }

                if (info.Description is null && steam.SteamAppId is long appId && await _client.GetSteamDetailsAsync(appId, ct) is { } details)
                {
                    info.Description = details.Description;
                    info.InfoUrl ??= steam.PageUrl;
                    info.Developer ??= details.Developer;
                    info.Publisher ??= details.Publisher;
                    info.Genre ??= details.Genre;
                }
            }

            if ((needCover && info.Cover is null) || (needHero && info.Hero is null))
            {
                var gog = await _client.FindGogGameAsync(title, ct);
                if (gog is not null)
                {
                    if (needCover && info.Cover is null)
                    {
                        info.Cover = await Image(gog.CoverUrl, "cover");
                    }

                    if (needHero && info.Hero is null)
                    {
                        info.Hero = await Image(gog.HeroUrl, "hero");
                    }

                    info.InfoUrl ??= gog.PageUrl;
                }
            }
        }

        // 5. No box anywhere: the title screen (or a screenshot) is better than an empty cover.
        if (needCover && info.Cover is null)
        {
            info.Cover = await DownloadArtAsync(databaseName, title, year, ArtworkKind.Title, File("cover"), ct)
                ?? (launchBox?.TitleScreen is { } ts ? await Image(LaunchBoxIndex.ImageUrl(ts), "cover") : null)
                ?? await DownloadArtAsync(databaseName, title, year, ArtworkKind.Snap, File("cover"), ct)
                ?? (launchBox?.Screenshot is { } shot ? await Image(LaunchBoxIndex.ImageUrl(shot), "cover") : null);
        }

        return info;
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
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

    private Task<LaunchBoxIndex?>? _launchBox;
    private DateTime _launchBoxFailedUtc;
    private readonly object _launchBoxGate = new();

    private string LaunchBoxFile => Path.Combine(Path.GetDirectoryName(DownloadedFile)!, "launchbox-dos.json.gz");

    /// <summary>
    /// The DOS games of the LaunchBox Games Database. Its full database (about 100 MB) is downloaded once and
    /// every 3 months; only the DOS games are kept, in a small file. Null when unavailable.
    /// </summary>
    public async Task<LaunchBoxIndex?> GetLaunchBoxAsync(CancellationToken ct = default)
    {
        Task<LaunchBoxIndex?>? task;
        lock (_launchBoxGate)
        {
            if (_launchBox is null && DateTime.UtcNow - _launchBoxFailedUtc > TimeSpan.FromMinutes(30))
            {
                _launchBox = Task.Run(LoadLaunchBoxAsync);
            }

            task = _launchBox;
        }

        var index = task is null ? null : await task.WaitAsync(ct);
        if (index is null && task is { IsCompleted: true })
        {
            lock (_launchBoxGate)
            {
                if (ReferenceEquals(_launchBox, task))
                {
                    _launchBox = null;
                    _launchBoxFailedUtc = DateTime.UtcNow;
                }
            }
        }

        return index;
    }

    private async Task<LaunchBoxIndex?> LoadLaunchBoxAsync()
    {
        var file = LaunchBoxFile;
        var cached = File.Exists(file) ? new FileInfo(file) : null;
        if (cached is not null && DateTime.UtcNow - cached.LastWriteTimeUtc < TimeSpan.FromDays(90) && LaunchBoxIndex.Load(file) is { } fresh)
        {
            return fresh;
        }

        var zip = Path.Combine(Path.GetTempPath(), "DOSBoxW11-LaunchBox-Metadata.zip");
        using (var activity = Activity.Begin("Downloading the LaunchBox game database (only once)…"))
        {
            try
            {
                var shown = -1;
                var progress = new Progress<double>(f =>
                {
                    var percent = (int)(f * 100);
                    if (percent != shown)
                    {
                        shown = percent;
                        activity.Report($"Downloading the LaunchBox game database (only once)… {percent}%");
                    }
                });
                if (await _client.DownloadFileAsync(LaunchBoxIndex.MetadataUrl, zip, progress))
                {
                    activity.Report("Reading the LaunchBox game database…");
                    var games = await Task.Run(() => LaunchBoxIndex.ReadMetadataZip(zip));
                    if (games.Count > 0)
                    {
                        LaunchBoxIndex.Save(games, file);
                        Log($"LaunchBox: {games.Count} DOS games.");
                        return new LaunchBoxIndex(games);
                    }
                }

                Log("Could not download the LaunchBox game database.");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
            {
                Log("Could not read the LaunchBox game database: " + ex.Message);
            }
            finally
            {
                try
                {
                    File.Delete(zip);
                }
                catch (IOException)
                {
                }
            }
        }

        // An older copy is better than nothing.
        return cached is null ? null : LaunchBoxIndex.Load(file);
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
