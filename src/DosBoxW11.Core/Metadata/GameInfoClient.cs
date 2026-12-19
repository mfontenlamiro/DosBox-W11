using System.Globalization;
using System.Net;
using System.Text.Json;

namespace DosBoxW11.Core.Metadata;

/// <summary>Kinds of artwork in the libretro-thumbnails DOS collection.</summary>
public enum ArtworkKind
{
    /// <summary>Front of the box (portrait) — used as the cover.</summary>
    Boxart,

    /// <summary>In-game screenshot — used as the banner on the game page.</summary>
    Snap,

    /// <summary>Title screen.</summary>
    Title,
}

/// <summary>Game information from Wikipedia and Wikidata.</summary>
public sealed record WikiInfo(
    string ArticleTitle,
    string PageUrl,
    string? Description,
    string? ImageUrl,
    int? Year,
    string? Developer,
    string? Publisher,
    string? Genre);

/// <summary>A game found in a store, with links to its artwork.</summary>
public sealed record StoreGame(string Store, string Name, string? PageUrl, string? CoverUrl, string? HeroUrl, string? HeaderUrl, long? SteamAppId);

/// <summary>Details of a game from a store page.</summary>
public sealed record StoreDetails(string? Description, string? Genre, string? Developer, string? Publisher, int? Year);

/// <summary>
/// Downloads artwork (libretro-thumbnails, on GitHub) and descriptions (Wikipedia, Wikidata).
/// No account or API key is needed. Every method returns null instead of throwing when something is
/// not found or the network is unavailable.
/// </summary>
public sealed class GameInfoClient
{
    public const string ArtworkBaseUrl = "https://raw.githubusercontent.com/libretro-thumbnails/DOS/master/";
    private const string WikipediaApi = "https://en.wikipedia.org/w/api.php";
    private const string WikipediaRest = "https://en.wikipedia.org/api/rest_v1/page/summary/";
    private const string WikidataEntity = "https://www.wikidata.org/wiki/Special:EntityData/";
    private const string WikidataApi = "https://www.wikidata.org/w/api.php";

    private readonly HttpClient _http;

    public GameInfoClient(HttpClient http)
    {
        _http = http;
    }

    /// <summary>An HTTP client set up for these services.</summary>
    public static HttpClient CreateHttpClient()
    {
        var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DOSBoxW11/1.0 (DOS game launcher)");
        return http;
    }

    // ---- Artwork ------------------------------------------------------------------------------

    public static string ArtworkUrl(ArtworkKind kind, string fileName) =>
        ArtworkBaseUrl + kind switch
        {
            ArtworkKind.Boxart => "Named_Boxarts/",
            ArtworkKind.Snap => "Named_Snaps/",
            _ => "Named_Titles/",
        } + Uri.EscapeDataString(fileName) + ".png";

    /// <summary>
    /// Downloads artwork for a database name into <paramref name="destination"/> (a .png path).
    /// Returns the path, or null when there is no such artwork.
    /// </summary>
    public async Task<string?> DownloadArtworkAsync(string databaseName, int? year, ArtworkKind kind, string destination, CancellationToken ct = default)
    {
        var name = DosGameDatabase.ThumbnailName(databaseName);
        var variants = new List<string> { name };
        if (year is int y)
        {
            variants.Add($"{name} ({y})");
        }

        var display = DosGameDatabase.ThumbnailName(DosGameDatabase.DisplayTitle(databaseName));
        if (display != name)
        {
            variants.Add(display);
        }

        foreach (var variant in variants)
        {
            var bytes = await GetBytesAsync(ArtworkUrl(kind, variant), ct).ConfigureAwait(false);
            if (bytes is { Length: > 8 } && IsImage(bytes))
            {
                await SaveAsync(bytes, destination, ct).ConfigureAwait(false);
                return destination;
            }
        }

        return null;
    }

    /// <summary>The list of every image of the collection (GitHub API; jsDelivr as a fallback).</summary>
    public const string ThumbnailListUrl = "https://api.github.com/repos/libretro-thumbnails/DOS/git/trees/master?recursive=1";
    public const string ThumbnailListFallbackUrl = "https://data.jsdelivr.com/v1/package/gh/libretro-thumbnails/DOS@master/flat";

    /// <summary>Paths of all images in the collection ("Named_Boxarts/Doom.png"…), or null when unavailable.</summary>
    public async Task<List<string>?> GetThumbnailPathsAsync(CancellationToken ct = default)
    {
        using (var doc = await GetJsonAsync(ThumbnailListUrl, ct).ConfigureAwait(false))
        {
            if (doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("tree", out var tree))
            {
                var paths = tree.EnumerateArray().Select(e => Str(e, "path")).Where(p => p is not null).Select(p => p!).ToList();
                if (paths.Count > 1000)
                {
                    return paths;
                }
            }
        }

        using (var doc = await GetJsonAsync(ThumbnailListFallbackUrl, ct).ConfigureAwait(false))
        {
            if (doc is not null && doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("files", out var files))
            {
                var paths = files.EnumerateArray().Select(e => Str(e, "name")).Where(p => p is not null).Select(p => p!.TrimStart('/')).ToList();
                if (paths.Count > 1000)
                {
                    return paths;
                }
            }
        }

        return null;
    }

    /// <summary>Downloads one image of the collection by its file name (without ".png").</summary>
    public async Task<string?> DownloadArtworkFileAsync(ArtworkKind kind, string fileName, string destination, CancellationToken ct = default)
    {
        var bytes = await GetBytesAsync(ArtworkUrl(kind, fileName), ct).ConfigureAwait(false);
        if (bytes is not { Length: > 8 } || !IsImage(bytes))
        {
            return null;
        }

        await SaveAsync(bytes, destination, ct).ConfigureAwait(false);
        return destination;
    }

    /// <summary>Downloads any image URL into <paramref name="destination"/>. Returns null on failure.</summary>
    public async Task<string?> DownloadImageAsync(string url, string destination, CancellationToken ct = default)
    {
        var bytes = await GetBytesAsync(url, ct).ConfigureAwait(false);
        if (bytes is null || !IsImage(bytes))
        {
            return null;
        }

        await SaveAsync(bytes, destination, ct).ConfigureAwait(false);
        return destination;
    }

    private static async Task SaveAsync(byte[] bytes, string destination, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".tmp";
        await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
        File.Move(temp, destination, overwrite: true);
    }

    public static bool IsImage(ReadOnlySpan<byte> b) =>
        (b.Length > 8 && b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G')
        || (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
        || (b.Length > 6 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F')
        || (b.Length > 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F' && b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P');

    // ---- Wikipedia / Wikidata -----------------------------------------------------------------

    /// <summary>Finds the Wikipedia article of a video game and reads its summary and Wikidata facts.</summary>
    public async Task<WikiInfo?> GetWikipediaInfoAsync(string title, int? year, CancellationToken ct = default)
    {
        var page = await FindArticleAsync(title, year, ct).ConfigureAwait(false);
        if (page is null)
        {
            return null;
        }

        var (articleTitle, pageUrl, description, image, wikidataId) = page.Value;
        int? wikiYear = null;
        string? developer = null, publisher = null, genre = null;
        if (wikidataId is not null)
        {
            (wikiYear, developer, publisher, genre) = await GetWikidataFactsAsync(wikidataId, ct).ConfigureAwait(false);
        }

        return new WikiInfo(articleTitle, pageUrl, description, image, wikiYear, developer, publisher, genre);
    }

    private async Task<(string Title, string Url, string? Extract, string? Image, string? Wikidata)?> FindArticleAsync(string title, int? year, CancellationToken ct)
    {
        var candidates = new List<string>();
        if (year is int y)
        {
            candidates.Add($"{title} ({y} video game)");
        }

        candidates.Add($"{title} (video game)");
        candidates.Add(title);

        foreach (var candidate in candidates)
        {
            if (await GetSummaryAsync(candidate, year, ct).ConfigureAwait(false) is { } found)
            {
                return found;
            }
        }

        // Full-text search as a last resort.
        var url = $"{WikipediaApi}?action=query&list=search&format=json&srnamespace=0&srlimit=6&srsearch={Uri.EscapeDataString(title + " DOS video game")}";
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("search", out var results))
        {
            return null;
        }

        var wanted = DosGameDatabase.NormalizeTitle(title);
        foreach (var r in results.EnumerateArray())
        {
            var resultTitle = r.GetProperty("title").GetString() ?? string.Empty;
            var bare = resultTitle.Split(" (")[0];
            var normalized = DosGameDatabase.NormalizeTitle(bare);
            if (normalized == wanted || normalized.StartsWith(wanted + " ", StringComparison.Ordinal) || wanted.StartsWith(normalized + " ", StringComparison.Ordinal))
            {
                if (await GetSummaryAsync(resultTitle, year, ct).ConfigureAwait(false) is { } found)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private async Task<(string Title, string Url, string? Extract, string? Image, string? Wikidata)?> GetSummaryAsync(string articleTitle, int? year, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(WikipediaRest + Uri.EscapeDataString(articleTitle.Replace(' ', '_')), ct).ConfigureAwait(false);
        if (doc is null)
        {
            return null;
        }

        var root = doc.RootElement;
        if (Str(root, "type") is "disambiguation" or null)
        {
            return null;
        }

        var shortDescription = Str(root, "description") ?? string.Empty;
        var extract = Str(root, "extract");
        var isGame = shortDescription.Contains("video game", StringComparison.OrdinalIgnoreCase)
            || shortDescription.Contains("computer game", StringComparison.OrdinalIgnoreCase)
            || (extract?.Contains("video game", StringComparison.OrdinalIgnoreCase) ?? false);
        if (!isGame)
        {
            return null;
        }

        // A different game with the same name: accept only when the year is close.
        if (year is int y && extract is not null)
        {
            var years = System.Text.RegularExpressions.Regex.Matches(extract, @"\b(19[7-9]\d|20[0-2]\d)\b")
                .Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
            if (years.Count > 0 && years.All(x => Math.Abs(x - y) > 3))
            {
                return null;
            }
        }

        string? image = null;
        if (root.TryGetProperty("originalimage", out var img) && Str(img, "source") is { } src)
        {
            image = src;
        }
        else if (root.TryGetProperty("thumbnail", out var thumb) && Str(thumb, "source") is { } tsrc)
        {
            image = tsrc;
        }

        var url = root.TryGetProperty("content_urls", out var urls) && urls.TryGetProperty("desktop", out var desktop) && Str(desktop, "page") is { } page
            ? page
            : "https://en.wikipedia.org/wiki/" + Uri.EscapeDataString(articleTitle.Replace(' ', '_'));
        return (Str(root, "title") ?? articleTitle, url, extract, image, Str(root, "wikibase_item"));
    }

    private async Task<(int? Year, string? Developer, string? Publisher, string? Genre)> GetWikidataFactsAsync(string id, CancellationToken ct)
    {
        using var doc = await GetJsonAsync($"{WikidataEntity}{Uri.EscapeDataString(id)}.json", ct).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty("entities", out var entities))
        {
            return default;
        }

        JsonElement entity = default;
        foreach (var e in entities.EnumerateObject())
        {
            entity = e.Value;
            break;
        }

        if (entity.ValueKind != JsonValueKind.Object || !entity.TryGetProperty("claims", out var claims))
        {
            return default;
        }

        var developers = ItemIds(claims, "P178");
        var publishers = ItemIds(claims, "P123");
        var genres = ItemIds(claims, "P136");
        int? year = null;
        if (claims.TryGetProperty("P577", out var dates))
        {
            foreach (var d in dates.EnumerateArray())
            {
                if (d.TryGetProperty("mainsnak", out var snak) && snak.TryGetProperty("datavalue", out var dv)
                    && dv.TryGetProperty("value", out var v) && Str(v, "time") is { Length: > 5 } time
                    && int.TryParse(time.AsSpan(1, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out var yy))
                {
                    year = year is null ? yy : Math.Min(year.Value, yy);
                }
            }
        }

        var ids = developers.Take(2).Concat(publishers.Take(2)).Concat(genres.Take(1)).Distinct().ToList();
        var labels = await GetLabelsAsync(ids, ct).ConfigureAwait(false);
        string? Join(IEnumerable<string> list) =>
            list.Take(2).Select(i => labels.GetValueOrDefault(i)).Where(s => !string.IsNullOrEmpty(s)).ToList() is { Count: > 0 } l ? string.Join(", ", l) : null;

        var genre = genres.Select(g => labels.GetValueOrDefault(g)).FirstOrDefault(s => !string.IsNullOrEmpty(s));
        if (genre is not null)
        {
            genre = char.ToUpperInvariant(genre[0]) + genre[1..];
        }

        return (year, Join(developers), Join(publishers), genre);
    }

    private async Task<Dictionary<string, string>> GetLabelsAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ids.Count == 0)
        {
            return result;
        }

        var url = $"{WikidataApi}?action=wbgetentities&format=json&props=labels&languages=en&ids={Uri.EscapeDataString(string.Join('|', ids))}";
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty("entities", out var entities))
        {
            return result;
        }

        foreach (var e in entities.EnumerateObject())
        {
            if (e.Value.TryGetProperty("labels", out var labels) && labels.TryGetProperty("en", out var en) && Str(en, "value") is { } label)
            {
                result[e.Name] = label;
            }
        }

        return result;
    }

    private static List<string> ItemIds(JsonElement claims, string property)
    {
        var ids = new List<string>();
        if (!claims.TryGetProperty(property, out var list))
        {
            return ids;
        }

        foreach (var claim in list.EnumerateArray())
        {
            if (claim.TryGetProperty("mainsnak", out var snak) && snak.TryGetProperty("datavalue", out var dv)
                && dv.TryGetProperty("value", out var v) && Str(v, "id") is { } id)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    // ---- Stores (Steam, GOG) -------------------------------------------------------------------

    /// <summary>
    /// A Steam game whose name is exactly <paramref name="title"/> (ignoring case, punctuation and leading
    /// articles), or null. Many DOS classics are sold on Steam.
    /// </summary>
    public async Task<StoreGame?> FindSteamGameAsync(string title, CancellationToken ct = default)
    {
        var url = "https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(title);
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var key = DosGameDatabase.NormalizeTitle(title);
        foreach (var item in items.EnumerateArray())
        {
            if (Str(item, "name") is { } name && DosGameDatabase.NormalizeTitle(name) == key
                && item.TryGetProperty("id", out var idEl) && idEl.TryGetInt64(out var id))
            {
                var art = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/";
                return new StoreGame("Steam", name, $"https://store.steampowered.com/app/{id}/", art + "library_600x900.jpg", art + "library_hero.jpg", art + "header.jpg", id);
            }
        }

        return null;
    }

    /// <summary>Description, genre, developer, publisher and year of a Steam game.</summary>
    public async Task<StoreDetails?> GetSteamDetailsAsync(long appId, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync($"https://store.steampowered.com/api/appdetails?l=english&appids={appId}", ct).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty(appId.ToString(CultureInfo.InvariantCulture), out var app)
            || !app.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        static string? First(JsonElement e, string name, string? field = null)
        {
            if (!e.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var x in list.EnumerateArray())
            {
                var v = field is null ? (x.ValueKind == JsonValueKind.String ? x.GetString() : null) : Str(x, field);
                if (!string.IsNullOrWhiteSpace(v))
                {
                    return v;
                }
            }

            return null;
        }

        int? year = null;
        if (data.TryGetProperty("release_date", out var rd) && Str(rd, "date") is { } date)
        {
            var m = System.Text.RegularExpressions.Regex.Match(date, @"\b(19[7-9]\d|20\d\d)\b");
            year = m.Success ? int.Parse(m.Value, CultureInfo.InvariantCulture) : null;
        }

        var description = Str(data, "short_description");
        description = description is null ? null : WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(description, "<[^>]+>", string.Empty)).Trim();
        return new StoreDetails(
            string.IsNullOrWhiteSpace(description) ? null : description,
            First(data, "genres", "description"),
            First(data, "developers"),
            First(data, "publishers"),
            year);
    }

    /// <summary>A GOG.com game whose name is exactly <paramref name="title"/>, or null.</summary>
    public async Task<StoreGame?> FindGogGameAsync(string title, CancellationToken ct = default)
    {
        var url = "https://catalog.gog.com/v1/catalog?limit=10&order=desc:score&productType=in:game,pack&query=like:" + Uri.EscapeDataString(title);
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        if (doc is null || !doc.RootElement.TryGetProperty("products", out var products) || products.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var key = DosGameDatabase.NormalizeTitle(title);
        foreach (var p in products.EnumerateArray())
        {
            if (Str(p, "title") is { } name && DosGameDatabase.NormalizeTitle(name) == key)
            {
                var slug = Str(p, "slug");
                return new StoreGame("GOG", name, slug is null ? null : $"https://www.gog.com/game/{slug}", Str(p, "coverVertical"), Str(p, "coverHorizontal"), null, null);
            }
        }

        return null;
    }

    /// <summary>Downloads a (big) file to disk, reporting progress from 0 to 1. Returns false on failure.</summary>
    public async Task<bool> DownloadFileAsync(string url, string destination, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var total = response.Content.Headers.ContentLength ?? 0;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var file = File.Create(destination + ".part"))
            {
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    if (total > 0)
                    {
                        progress?.Report((double)done / total);
                    }
                }
            }

            File.Move(destination + ".part", destination, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    // ---- HTTP ---------------------------------------------------------------------------------

    private async Task<byte[]?> GetBytesAsync(string url, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct)
    {
        var bytes = await GetBytesAsync(url, ct).ConfigureAwait(false);
        if (bytes is null)
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
