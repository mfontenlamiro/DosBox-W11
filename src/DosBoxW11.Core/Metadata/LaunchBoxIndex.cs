using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;

namespace DosBoxW11.Core.Metadata;

/// <summary>One MS-DOS game of the LaunchBox Games Database, with the names of its best images.</summary>
public sealed class LaunchBoxGame
{
    [JsonPropertyName("i")] public long Id { get; set; }

    [JsonPropertyName("n")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("a")] public List<string>? AlternateNames { get; set; }

    [JsonPropertyName("y")] public int? Year { get; set; }

    [JsonPropertyName("o")] public string? Overview { get; set; }

    [JsonPropertyName("d")] public string? Developer { get; set; }

    [JsonPropertyName("p")] public string? Publisher { get; set; }

    [JsonPropertyName("g")] public string? Genres { get; set; }

    /// <summary>File name of the front of the box (on images.launchbox-app.com).</summary>
    [JsonPropertyName("c")] public string? Cover { get; set; }

    /// <summary>File name of a gameplay screenshot.</summary>
    [JsonPropertyName("s")] public string? Screenshot { get; set; }

    /// <summary>File name of the title screen.</summary>
    [JsonPropertyName("t")] public string? TitleScreen { get; set; }

    [JsonIgnore] internal int CoverRank { get; set; } = int.MaxValue;

    [JsonIgnore] internal int ScreenshotRank { get; set; } = int.MaxValue;

    [JsonIgnore] internal int TitleRank { get; set; } = int.MaxValue;

    /// <summary>The first genre ("Strategy; Simulation" → "Strategy").</summary>
    [JsonIgnore]
    public string? MainGenre => Genres?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
}

/// <summary>
/// The MS-DOS games of the LaunchBox Games Database (gamesdb.launchbox-app.com): names, years, descriptions,
/// developers and box art for many more DOS games than the other free sources. The database is published as
/// one big ZIP (Metadata.zip); only its DOS games are kept, in a small local file.
/// </summary>
public sealed class LaunchBoxIndex
{
    public const string MetadataUrl = "https://gamesdb.launchbox-app.com/Metadata.zip";
    public const string ImageBaseUrl = "https://images.launchbox-app.com/";

    private static readonly JsonSerializerOptions JsonOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    // Preferred kinds of box art and regions, best first.
    private static readonly string[] CoverTypes = { "Box - Front", "Box - Front - Reconstructed", "Fanart - Box - Front" };
    private static readonly string[] Regions = { "North America", "United States", "World", string.Empty, "Europe", "United Kingdom" };

    private readonly Dictionary<string, List<LaunchBoxGame>> _byTitle = new(StringComparer.Ordinal);

    public LaunchBoxIndex(IReadOnlyList<LaunchBoxGame> games)
    {
        Games = games;
        foreach (var g in games)
        {
            foreach (var name in new[] { g.Name }.Concat(g.AlternateNames ?? new List<string>()))
            {
                var key = DosGameDatabase.NormalizeTitle(name);
                if (key.Length == 0)
                {
                    continue;
                }

                if (!_byTitle.TryGetValue(key, out var list))
                {
                    _byTitle[key] = list = new List<LaunchBoxGame>();
                }

                if (!list.Contains(g))
                {
                    list.Add(g);
                }
            }
        }
    }

    public IReadOnlyList<LaunchBoxGame> Games { get; }

    public static string ImageUrl(string fileName) => ImageBaseUrl + string.Join('/', fileName.Split('/').Select(Uri.EscapeDataString));

    /// <summary>
    /// The game with this title (or the database name's title), the one of the closest year when several
    /// share it. Null when no game has exactly that title.
    /// </summary>
    public LaunchBoxGame? Find(string title, int? year, string? databaseName = null)
    {
        foreach (var name in new[] { title, databaseName is null ? null : DosGameDatabase.DisplayTitle(StripTags(databaseName)) })
        {
            if (string.IsNullOrWhiteSpace(name) || !_byTitle.TryGetValue(DosGameDatabase.NormalizeTitle(name), out var list))
            {
                continue;
            }

            var best = list
                .Where(g => year is null || g.Year is null || Math.Abs(g.Year.Value - year.Value) <= 2)
                .OrderBy(g => year is null || g.Year is null ? 1 : Math.Abs(g.Year.Value - year.Value))
                .ThenByDescending(g => g.Cover is not null)
                .FirstOrDefault();
            if (best is not null)
            {
                return best;
            }
        }

        return null;
    }

    /// <summary>"Theme Park (1994)(Bullfrog)" → "Theme Park".</summary>
    private static string StripTags(string name)
    {
        var cut = name.IndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? name[..cut] : name;
    }

    // ---- Building from Metadata.zip -----------------------------------------------------------

    /// <summary>Reads the DOS games out of LaunchBox's Metadata.zip (two passes over Metadata.xml).</summary>
    public static List<LaunchBoxGame> ReadMetadataZip(string zipPath, CancellationToken ct = default)
    {
        var games = new Dictionary<long, LaunchBoxGame>();
        using (var xml = OpenMetadataXml(zipPath, out var zip))
        using (zip)
        {
            ReadGames(xml, games, ct);
        }

        using (var xml = OpenMetadataXml(zipPath, out var zip))
        using (zip)
        {
            ReadNamesAndImages(xml, games, ct);
        }

        return games.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static XmlReader OpenMetadataXml(string zipPath, out ZipArchive zip)
    {
        zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("Metadata.xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("Metadata.xml was not found in the LaunchBox database.");
        return XmlReader.Create(entry.Open(), new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Ignore });
    }

    /// <summary>Reads the &lt;Game&gt; elements of the MS-DOS platform.</summary>
    private static void ReadGames(XmlReader xml, Dictionary<long, LaunchBoxGame> games, CancellationToken ct)
    {
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.Depth != 1 || xml.Name != "Game")
            {
                continue;
            }

            ct.ThrowIfCancellationRequested();
            var fields = ReadFields(xml);
            if (!string.Equals(Get(fields, "Platform"), "MS-DOS", StringComparison.OrdinalIgnoreCase)
                || !long.TryParse(Get(fields, "DatabaseID"), out var id)
                || Get(fields, "Name") is not { Length: > 0 } name)
            {
                continue;
            }

            int? year = int.TryParse(Get(fields, "ReleaseYear"), out var y) && y is > 1970 and < 2100 ? y : null;
            if (year is null && Get(fields, "ReleaseDate") is { Length: >= 4 } date && int.TryParse(date[..4], out y) && y is > 1970 and < 2100)
            {
                year = y;
            }

            games[id] = new LaunchBoxGame
            {
                Id = id,
                Name = name,
                Year = year,
                Overview = Get(fields, "Overview"),
                Developer = Get(fields, "Developer"),
                Publisher = Get(fields, "Publisher"),
                Genres = Get(fields, "Genres"),
            };
        }
    }

    /// <summary>Reads alternate names and images of the games found in the first pass.</summary>
    private static void ReadNamesAndImages(XmlReader xml, Dictionary<long, LaunchBoxGame> games, CancellationToken ct)
    {
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.Depth != 1 || xml.Name is not ("GameAlternateName" or "GameImage"))
            {
                continue;
            }

            ct.ThrowIfCancellationRequested();
            var kind = xml.Name;
            var fields = ReadFields(xml);
            if (!long.TryParse(Get(fields, "DatabaseID"), out var id) || !games.TryGetValue(id, out var game))
            {
                continue;
            }

            if (kind == "GameAlternateName")
            {
                if (Get(fields, "AlternateName") is { Length: > 0 } alt && !alt.Equals(game.Name, StringComparison.OrdinalIgnoreCase))
                {
                    (game.AlternateNames ??= new List<string>()).Add(alt);
                }

                continue;
            }

            if (Get(fields, "FileName") is not { Length: > 0 } file)
            {
                continue;
            }

            var type = Get(fields, "Type") ?? string.Empty;
            var region = Array.IndexOf(Regions, Get(fields, "Region") ?? string.Empty);
            var regionRank = region < 0 ? Regions.Length : region;
            var coverType = Array.IndexOf(CoverTypes, type);
            if (coverType >= 0)
            {
                var rank = (coverType * 10) + regionRank;
                if (rank < game.CoverRank)
                {
                    game.CoverRank = rank;
                    game.Cover = file;
                }
            }
            else if (type == "Screenshot - Gameplay" && regionRank < game.ScreenshotRank)
            {
                game.ScreenshotRank = regionRank;
                game.Screenshot = file;
            }
            else if (type == "Screenshot - Game Title" && regionRank < game.TitleRank)
            {
                game.TitleRank = regionRank;
                game.TitleScreen = file;
            }
        }
    }

    /// <summary>The simple child elements of the current element, by name.</summary>
    private static Dictionary<string, string> ReadFields(XmlReader xml)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        if (xml.IsEmptyElement)
        {
            return fields;
        }

        var depth = xml.Depth;
        xml.Read();
        while (!xml.EOF && xml.Depth > depth)
        {
            if (xml.NodeType == XmlNodeType.Element)
            {
                var name = xml.Name;
                if (xml.IsEmptyElement)
                {
                    xml.Read();
                    continue;
                }

                var text = xml.ReadElementContentAsString();
                fields[name] = text.Trim();
            }
            else
            {
                xml.Read();
            }
        }

        return fields;
    }

    private static string? Get(Dictionary<string, string> fields, string name) =>
        fields.TryGetValue(name, out var v) && v.Length > 0 ? v : null;

    // ---- Local file ---------------------------------------------------------------------------

    public static void Save(IReadOnlyList<LaunchBoxGame> games, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = File.Create(path + ".tmp"))
        using (var gzip = new GZipStream(stream, CompressionLevel.SmallestSize))
        {
            JsonSerializer.Serialize(gzip, games, JsonOptions);
        }

        File.Move(path + ".tmp", path, overwrite: true);
    }

    public static LaunchBoxIndex? Load(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            var games = JsonSerializer.Deserialize<List<LaunchBoxGame>>(gzip, JsonOptions);
            return games is { Count: > 0 } ? new LaunchBoxIndex(games) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
