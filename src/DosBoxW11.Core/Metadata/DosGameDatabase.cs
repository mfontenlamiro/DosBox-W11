using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Metadata;

/// <summary>One file of one game release in the DOS game database.</summary>
public sealed class DatEntry
{
    /// <summary>Database name, e.g. <c>Lion King, The</c>. Also the artwork file name.</summary>
    public required string Name { get; init; }

    public int? Year { get; init; }

    public string? Genre { get; init; }

    /// <summary>Developer (in this database sometimes the publisher).</summary>
    public string? Developer { get; init; }

    public string? Language { get; init; }

    /// <summary>File name of the identifying file (main program or disk image).</summary>
    public required string RomName { get; init; }

    public long RomSize { get; init; }

    public uint RomCrc { get; init; }

    public string Title => DosGameDatabase.DisplayTitle(Name);
}

/// <summary>
/// A file of a game being identified. <see cref="FullPath"/> is null for files inside disc images;
/// <see cref="Crc"/> is set when it is already known (files inside a ZIP archive).
/// </summary>
public sealed record HostFile(string RelativePath, long Size, string? FullPath, uint? Crc = null)
{
    public string FileName => Path.GetFileName(RelativePath.Replace('\\', '/'));
}

/// <summary>How strongly a database entry matched.</summary>
public enum MatchKind
{
    /// <summary>Only the title looked similar.</summary>
    Title,

    /// <summary>A file with the same name and size (content not checked).</summary>
    FileSize,

    /// <summary>A file with exactly the same content (size and CRC).</summary>
    Exact,
}

/// <summary>A database game that may be the game being identified.</summary>
public sealed record GameMatch(string Name, int? Year, string? Genre, string? Developer, int Score, MatchKind Kind, string? MatchedFile)
{
    public string Title => DosGameDatabase.DisplayTitle(Name);

    /// <summary>Year, genre and developer, e.g. "1994 · Strategy · Electronic Arts".</summary>
    public string Summary => string.Join(" · ", new[] { Year?.ToString(CultureInfo.InvariantCulture), Genre, Developer }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public string Reason => Kind switch
    {
        MatchKind.Exact => $"Exact file match: {MatchedFile}",
        MatchKind.FileSize => $"File match: {MatchedFile}",
        _ => "Similar name",
    };
}

/// <summary>Result of identifying a game.</summary>
public sealed record IdentifyResult(IReadOnlyList<GameMatch> Matches, bool IsConfident)
{
    public GameMatch? Best => Matches.Count > 0 ? Matches[0] : null;

    /// <summary>The best match when it is safe to apply without asking.</summary>
    public GameMatch? Confident => IsConfident ? Best : null;

    public static IdentifyResult None { get; } = new(Array.Empty<GameMatch>(), false);
}

/// <summary>
/// The DOS game database (libretro-database <c>dat/DOS.dat</c>, CC BY-SA 4.0): about 25,000 DOS game
/// releases with their main program or disk image (name, size, CRC32), release year, genre and developer.
/// Games are identified by their files first, and by name when no file matches.
/// </summary>
public sealed partial class DosGameDatabase
{
    public const string DownloadUrl = "https://raw.githubusercontent.com/libretro/libretro-database/master/dat/DOS.dat";

    private static readonly string[] IdentifyingExtensions = { ".exe", ".com", ".bat", ".ima", ".img" };

    /// <summary>Words that mark builds the user is unlikely to have when nothing else says so.</summary>
    private static readonly string[] UnlikelyWords = { "demo", "beta", "rough", "prototype", "preview", "build", "alpha", "trailer", "rolling" };

    /// <summary>Program names that say nothing about the game.</summary>
    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "main", "game", "start", "play", "run", "go", "setup", "install", "launch", "begin", "runme", "loader", "load",
        "intro", "menu", "dos", "exe", "program", "prog", "games", "new folder", "pc games", "dos games", "disk1", "disk",
    };

    private readonly List<DatEntry> _entries;
    private readonly Dictionary<long, List<DatEntry>> _bySize = new();
    private readonly Dictionary<string, List<DatEntry>> _byRomName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Distinct titles with their normalised form, for name matching.</summary>
    private readonly List<(string Name, string Key, string Compact, string[] Words, string MainKey)> _titles = new();
    private readonly Dictionary<string, List<DatEntry>> _byName = new(StringComparer.Ordinal);

    private DosGameDatabase(List<DatEntry> entries, string? version)
    {
        _entries = entries;
        Version = version;
        foreach (var e in entries)
        {
            Add(_bySize, e.RomSize, e);
            Add(_byRomName, e.RomName, e);
            if (!_byName.TryGetValue(e.Name, out var list))
            {
                _byName[e.Name] = list = new List<DatEntry>();
                var key = NormalizeTitle(e.Name);
                _titles.Add((e.Name, key, key.Replace(" ", string.Empty, StringComparison.Ordinal), key.Split(' ', StringSplitOptions.RemoveEmptyEntries), NormalizeTitle(MainTitle(e.Name))));
            }

            list.Add(e);
        }
    }

    public IReadOnlyList<DatEntry> Entries => _entries;

    /// <summary>Database version (date) from its header.</summary>
    public string? Version { get; }

    public int GameCount => _byName.Count;

    public static DosGameDatabase Load(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        return Parse(reader);
    }

    /// <summary>Parses a clrmamepro-format DAT file.</summary>
    public static DosGameDatabase Parse(TextReader reader)
    {
        var entries = new List<DatEntry>();
        string? version = null;
        Dictionary<string, string>? fields = null;
        string? block = null;
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var t = line.Trim();
            if (t.Length == 0)
            {
                continue;
            }

            if (t.EndsWith('(') && !t.StartsWith("rom", StringComparison.Ordinal))
            {
                block = t[..^1].Trim();
                fields = new Dictionary<string, string>(StringComparer.Ordinal);
                continue;
            }

            if (t == ")")
            {
                if (block == "game" && fields is not null && TryCreate(fields) is { } entry)
                {
                    entries.Add(entry);
                }
                else if (block == "clrmamepro" && fields is not null)
                {
                    fields.TryGetValue("version", out version);
                }

                block = null;
                fields = null;
                continue;
            }

            if (fields is null)
            {
                continue;
            }

            if (t.StartsWith("rom (", StringComparison.Ordinal) || t.StartsWith("rom(", StringComparison.Ordinal))
            {
                var tokens = Tokenize(t);
                for (var i = 0; i + 1 < tokens.Count; i++)
                {
                    switch (tokens[i])
                    {
                        case "name": fields["rom.name"] = tokens[++i]; break;
                        case "size": fields["rom.size"] = tokens[++i]; break;
                        case "crc": fields["rom.crc"] = tokens[++i]; break;
                    }
                }

                continue;
            }

            var space = t.IndexOf(' ');
            if (space > 0)
            {
                var value = t[(space + 1)..].Trim();
                if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                {
                    value = value[1..^1];
                }

                fields[t[..space]] = value;
            }
        }

        return new DosGameDatabase(entries, version);
    }

    private static DatEntry? TryCreate(Dictionary<string, string> f)
    {
        if (!f.TryGetValue("name", out var name) || !f.TryGetValue("rom.name", out var romName)
            || !f.TryGetValue("rom.size", out var sizeText) || !long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var size)
            || !f.TryGetValue("rom.crc", out var crcText) || !uint.TryParse(crcText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc))
        {
            return null;
        }

        int? year = f.TryGetValue("releaseyear", out var y) && int.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out var yy) && yy > 1970 ? yy : null;
        return new DatEntry
        {
            Name = name,
            Year = year,
            Genre = Empty(f.GetValueOrDefault("genre")),
            Developer = Empty(f.GetValueOrDefault("developer")),
            Language = Empty(f.GetValueOrDefault("language")),
            RomName = romName,
            RomSize = size,
            RomCrc = crc,
        };

        static string? Empty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            if (char.IsWhiteSpace(c) || c == '(' || c == ')')
            {
                i++;
            }
            else if (c == '"')
            {
                var end = line.IndexOf('"', i + 1);
                if (end < 0)
                {
                    end = line.Length;
                }

                tokens.Add(line[(i + 1)..end]);
                i = end + 1;
            }
            else
            {
                var start = i;
                while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] != '(' && line[i] != ')')
                {
                    i++;
                }

                tokens.Add(line[start..i]);
            }
        }

        return tokens;
    }

    // ---- Identification -----------------------------------------------------------------------

    /// <summary>Lists the files of a folder that can identify a game (programs and disk images).</summary>
    public static List<HostFile> CollectFiles(string folder, int maxDepth = 4)
    {
        var result = new List<HostFile>();
        if (Directory.Exists(folder))
        {
            Collect(folder, folder, 0, maxDepth, result);
        }

        return result;
    }

    private static void Collect(string root, string dir, int depth, int maxDepth, List<HostFile> result)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (IsIdentifying(file))
                {
                    try
                    {
                        result.Add(new HostFile(Path.GetRelativePath(root, file), new FileInfo(file).Length, file));
                    }
                    catch (IOException)
                    {
                    }
                }
            }

            if (depth < maxDepth)
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    Collect(root, sub, depth + 1, maxDepth, result);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static bool IsIdentifying(string path) =>
        IdentifyingExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Identifies a game from its files and the names it is known by (folder name, program name, title).
    /// Matching file contents are decisive; otherwise names are compared with the database titles.
    /// </summary>
    /// <param name="year">The release year the game's name gives, if any: games of that year are preferred.</param>
    public IdentifyResult Identify(IEnumerable<HostFile> files, IEnumerable<string?> nameHints, int maxResults = 10, int? year = null)
    {
        var hints = nameHints
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(h => NormalizeTitle(h!))
            .Where(h => h.Length >= 2 && !GenericNames.Contains(h))
            .Distinct()
            .ToList();
        var wantsUnlikely = hints.Any(h => UnlikelyWords.Any(w => HasWord(h, w)));

        var scores = new Dictionary<string, Candidate>(StringComparer.Ordinal);
        var crcCache = new Dictionary<string, uint?>(StringComparer.OrdinalIgnoreCase);
        var fileList = files.Where(f => IsIdentifying(f.RelativePath)).ToList();

        // 1. File matches.
        foreach (var file in fileList)
        {
            if (!_bySize.TryGetValue(file.Size, out var sameSize))
            {
                continue;
            }

            foreach (var e in sameSize)
            {
                var sameName = e.RomName.Equals(file.FileName, StringComparison.OrdinalIgnoreCase);
                if (file.FullPath is not null || file.Crc is not null)
                {
                    var crc = file.Crc;
                    if (crc is null && !crcCache.TryGetValue(file.FullPath!, out crc))
                    {
                        crc = TryCrc(file.FullPath!);
                        crcCache[file.FullPath!] = crc;
                    }

                    if (crc == e.RomCrc)
                    {
                        Get(scores, e).AddFile(sameName ? 100 : 90, MatchKind.Exact, file.FileName, e);
                    }
                }
                else if (sameName)
                {
                    Get(scores, e).AddFile(70, MatchKind.FileSize, file.FileName, e);
                }
            }
        }

        // 2. Name matches.
        if (hints.Count > 0)
        {
            foreach (var (name, key, compact, words, mainKey) in _titles)
            {
                var best = 0;
                foreach (var hint in hints)
                {
                    best = Math.Max(best, TitleScore(hint, key, compact, words, mainKey));
                }

                if (best > 0)
                {
                    var c = Get(scores, _byName[name][0]);
                    c.TitleScore = Math.Max(c.TitleScore, best);
                }
            }
        }

        // 3. Program names shared with a title candidate support it ("MAIN.EXE" for Theme Park).
        var fileNames = new HashSet<string>(fileList.Select(f => f.FileName), StringComparer.OrdinalIgnoreCase);
        foreach (var c in scores.Values.Where(c => c.TitleScore > 0 && c.FileScore == 0))
        {
            if (_byName[c.Name].Any(e => fileNames.Contains(e.RomName)))
            {
                c.TitleScore += 15;
            }
        }

        var matches = scores.Values
            .Select(c =>
            {
                var score = c.FileScore + c.TitleScore;
                if (!wantsUnlikely && UnlikelyWords.Any(w => HasWord(NormalizeTitle(c.Name), w)))
                {
                    score -= 15;
                }

                // "Cadaver (1990)" is the 1990 game, not "Cadaver: The Payoff" (1992).
                if (year is not null && c.TitleScore > 0)
                {
                    var closest = _byName[c.Name].Where(e => e.Year is not null).Select(e => Math.Abs(e.Year!.Value - year.Value)).DefaultIfEmpty(int.MaxValue).Min();
                    score += closest switch { 0 => 10, 1 => 6, _ => 0 };
                }

                var entry = c.Entry ?? _byName[c.Name].OrderBy(e => e.Year ?? int.MaxValue).First();
                return new GameMatch(c.Name, entry.Year, entry.Genre, entry.Developer, score, c.Kind, c.File);
            })
            .Where(m => m.Score > 0)
            .OrderByDescending(m => m.Score)
            .ThenBy(m => m.Name.Length)
            .Take(maxResults)
            .ToList();

        var confident = false;
        if (matches.Count > 0)
        {
            var top = matches[0];
            var second = matches.Count > 1 ? matches[1].Score : 0;
            confident = top.Kind != MatchKind.Title
                ? top.Score > second || top.Kind == MatchKind.Exact
                : (top.Score >= 40 && top.Score - second >= 15) || (top.Score >= 60 && top.Score - second >= 10);
        }

        return new IdentifyResult(matches, confident);
    }

    /// <summary>Searches the database by title, for the "Identify game" dialog.</summary>
    public IReadOnlyList<GameMatch> Search(string query, int maxResults = 50)
    {
        var q = NormalizeTitle(query);
        if (q.Length == 0)
        {
            return Array.Empty<GameMatch>();
        }

        var wantsUnlikely = UnlikelyWords.Any(w => HasWord(q, w));
        var results = new List<GameMatch>();
        foreach (var (name, key, compact, words, mainKey) in _titles)
        {
            var score = TitleScore(q, key, compact, words, mainKey);
            if (score == 0 && key.Contains(q, StringComparison.Ordinal))
            {
                score = 15;
            }

            if (score == 0)
            {
                continue;
            }

            if (!wantsUnlikely && UnlikelyWords.Any(w => HasWord(key, w)))
            {
                score -= 15;
            }

            var e = _byName[name].OrderBy(x => x.Year ?? int.MaxValue).First();
            results.Add(new GameMatch(name, e.Year, e.Genre, e.Developer, score, MatchKind.Title, null));
        }

        return results.OrderByDescending(r => r.Score).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Take(maxResults).ToList();
    }

    /// <summary>Looks up a game by its exact database name.</summary>
    public GameMatch? Find(string name)
    {
        if (!_byName.TryGetValue(name, out var list))
        {
            return null;
        }

        var e = list.OrderBy(x => x.Year ?? int.MaxValue).First();
        return new GameMatch(name, e.Year, e.Genre, e.Developer, 0, MatchKind.Title, null);
    }

    private static int TitleScore(string hint, string key, string compact, string[] words, string mainKey)
    {
        if (hint == key)
        {
            return 60;
        }

        // "monkey island 2" → "Monkey Island 2: LeChuck's Revenge"
        if (hint == mainKey && mainKey != key)
        {
            return 50;
        }

        var hintCompact = hint.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (hintCompact.Length >= 4 && hintCompact == compact)
        {
            return 55;
        }

        // "doom ii hell on earth" → "doom ii"
        // (a one-word title like "Monkey" says little about "monkey island 2")
        // (the longer the title that matches, the better: "bruce lee lives the fall…" is "Bruce Lee Lives", not "Bruce Lee")
        if (hint.StartsWith(key + " ", StringComparison.Ordinal) && key.Length >= 4)
        {
            return words.Length >= 2 ? 35 + Math.Min(10, (words.Length - 2) * 5) : 12;
        }

        // "a10 tank killer enhanced" → "A-10 Tank Killer"
        if (words.Length >= 2 && compact.Length >= 8 && hintCompact.StartsWith(compact, StringComparison.Ordinal))
        {
            return 30;
        }

        // "theme" → "theme park", "theme hospital"
        if (key.StartsWith(hint + " ", StringComparison.Ordinal) && hint.Length >= 3)
        {
            var extraWords = words.Length - hint.Split(' ').Length;
            return Math.Max(15, 30 - (extraWords * 3));
        }

        // 8.3 abbreviations: "themeprk" → "theme park", "simcity2" → "simcity 2000"
        if (hintCompact.Length >= 6 && compact.Length <= hintCompact.Length * 1.8 && compact[0] == hintCompact[0] && IsSubsequence(hintCompact, compact))
        {
            return 20;
        }

        // Shared words: "lemmings 2 tribes" ↔ "lemmings 2 the tribes"
        var hintWords = hint.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (hintWords.Length >= 2)
        {
            var common = hintWords.Intersect(words).Count();
            var jaccard = (double)common / hintWords.Union(words).Count();
            if (jaccard >= 0.5)
            {
                return (int)Math.Round(40 * jaccard);
            }
        }

        return 0;
    }

    private static bool IsSubsequence(string small, string big)
    {
        var j = 0;
        foreach (var c in big)
        {
            if (j < small.Length && small[j] == c)
            {
                j++;
            }
        }

        return j == small.Length;
    }

    private static bool HasWord(string normalized, string word) =>
        (" " + normalized + " ").Contains(" " + word + " ", StringComparison.Ordinal);

    private static uint? TryCrc(string path)
    {
        try
        {
            return Crc32.ComputeFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---- Names --------------------------------------------------------------------------------

    /// <summary>The title without its subtitle: "Monkey Island 2: LeChuck's Revenge" → "Monkey Island 2".</summary>
    public static string MainTitle(string name)
    {
        var title = DisplayTitle(name);
        var cut = title.IndexOfAny(new[] { ':', '–' });
        var dash = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && (cut < 0 || dash < cut))
        {
            cut = dash;
        }

        return cut > 0 ? title[..cut].Trim() : title;
    }

    /// <summary>"Lion King, The" → "The Lion King"; "Dig, The: Museum" → "The Dig: Museum".</summary>
    public static string DisplayTitle(string name)
    {
        var m = ArticleSuffix().Match(name);
        return m.Success ? $"{m.Groups[2].Value} {m.Groups[1].Value}{m.Groups[3].Value}" : name;
    }

    /// <summary>Lower-case words without punctuation or leading articles, for comparisons.</summary>
    public static string NormalizeTitle(string title)
    {
        var s = DisplayTitle(title.Trim());
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }

        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        // ("A-10 Tank Killer" keeps its "a")
        if (words.Count > 1 && (words[0] is "the" or "an" || (words[0] == "a" && !char.IsDigit(words[1][0]))))
        {
            words.RemoveAt(0);
        }

        return string.Join(' ', words);
    }

    /// <summary>File name used by libretro-thumbnails for a database name (&amp;*/:`&lt;&gt;?\| become _).</summary>
    public static string ThumbnailName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            sb.Append("&*/:`<>?\\|\"".Contains(c) ? '_' : c);
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"^(.*?), (The|A|An)((?:[:\-–].*| \(.*)?)$")]
    private static partial Regex ArticleSuffix();

    private static void Add<TKey>(Dictionary<TKey, List<DatEntry>> map, TKey key, DatEntry e) where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            map[key] = list = new List<DatEntry>();
        }

        list.Add(e);
    }

    private static Candidate Get(Dictionary<string, Candidate> scores, DatEntry e)
    {
        if (!scores.TryGetValue(e.Name, out var c))
        {
            scores[e.Name] = c = new Candidate(e.Name);
        }

        return c;
    }

    private sealed class Candidate(string name)
    {
        public string Name { get; } = name;

        public int FileScore { get; private set; }

        public int TitleScore { get; set; }

        public MatchKind Kind { get; private set; } = MatchKind.Title;

        public string? File { get; private set; }

        public DatEntry? Entry { get; private set; }

        public void AddFile(int score, MatchKind kind, string file, DatEntry entry)
        {
            if (score > FileScore)
            {
                FileScore = score;
                Kind = kind;
                File = file;
                Entry = entry;
            }
        }
    }
}
