using System.Text;
using System.Text.RegularExpressions;

namespace DosBoxW11.Core.Util;

/// <summary>Helpers for DOS 8.3 file names and host/DOS path conversion.</summary>
public static class DosPath
{
    private const string AllowedSpecial = "!#$%&'()-@^_`{}~";

    /// <summary>
    /// A release name as game collections write it (TOSEC style): the title, then the date in brackets, then
    /// more bracketed tags: "Captive (1990)(Mindscape Inc)", "Castles (1991)(Interplay)(Rev)[cr]".
    /// </summary>
    private static readonly Regex ReleaseTags = new(
        @"^(?<title>.*?)\s*\(\s*(?:[A-Za-z]+\.?\s+)?(?:\d{1,2}(?:st|nd|rd|th)?,?\s+)?(?<year>(?:19|20)[\dxX]{2})(?:-[\dxX]{2}(?:-[\dxX]{2})?)?\s*\)(?<tags>(?:\s*(?:\([^()]*\)|\[[^\[\]]*\]))*)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Tag = new(@"\(([^()]*)\)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>A version at the end of a title: "Doom v1.9", "Elite Plus v1.1a".</summary>
    private static readonly Regex TrailingVersion = new(
        @"\s+v\d+(?:\.\d+)*[a-z]?$", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>"Bard's Tale, The" → "The Bard's Tale".</summary>
    private static readonly Regex ArticleSuffix = new(
        @"^(.*?), (The|A|An)((?:\s*[:\-–].*)?)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Bracketed tags that describe the copy, not who made it.</summary>
    private static readonly Regex NotAPublisher = new(
        @"^(?:-|rev\b.*|v\d.*|disk.*|disc.*|cd.*|side.*|part.*|demo.*|beta.*|alpha.*|proto.*|shareware.*|freeware.*|cracked.*|[a-z]{2}(?:-[a-z]{2})*|[a-z]{2,3}(?:,[a-z]{2,3})*|\d+\s*(?:mb|kb).*|\d+(?:\.\d+)?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Splits a release name into the game's title, year and publisher:
    /// "Captive (1990)(Mindscape Inc)" → ("Captive", 1990, "Mindscape Inc");
    /// "Doom (December 10, 1993)" → ("Doom", 1993, null). Names without a date are returned as they are.
    /// </summary>
    public static ReleaseName ParseReleaseName(string name)
    {
        var trimmed = name.Trim();
        var m = ReleaseTags.Match(trimmed);
        if (!m.Success || m.Groups["title"].Length == 0)
        {
            return new ReleaseName(trimmed, null, null, false);
        }

        var title = TrailingVersion.Replace(m.Groups["title"].Value.Trim(), string.Empty);
        var article = ArticleSuffix.Match(title);
        if (article.Success)
        {
            title = $"{article.Groups[2].Value} {article.Groups[1].Value}{article.Groups[3].Value}";
        }

        var yearText = m.Groups["year"].Value;
        int? year = yearText.Any(c => c is 'x' or 'X') ? null : int.Parse(yearText, System.Globalization.CultureInfo.InvariantCulture);

        // The publisher is the first bracketed tag after the date, unless it is a disk number, a language…
        string? publisher = null;
        var first = Tag.Match(m.Groups["tags"].Value);
        if (first.Success && m.Groups["tags"].Value.TrimStart().StartsWith('('))
        {
            var p = first.Groups[1].Value.Trim();
            if (p.Length > 1 && !NotAPublisher.IsMatch(p))
            {
                publisher = p;
            }
        }

        return new ReleaseName(title, year, publisher, true);
    }

    /// <summary>Splits a release date off a name ("Doom (December 10, 1993)" → "Doom", 1993; "Captive (1990)(Mindscape)" → "Captive", 1990).</summary>
    public static (string Name, int? Year) SplitYear(string name)
    {
        var r = ParseReleaseName(name);
        return r.HasDate ? (r.Title, r.Year) : (name, null);
    }

    /// <summary>True if <paramref name="name"/> is a valid DOS 8.3 name that DOS programs can address directly.</summary>
    public static bool IsValid83(string name)
    {
        if (string.IsNullOrEmpty(name) || name is "." or "..")
        {
            return false;
        }

        var dot = name.IndexOf('.');
        string baseName, ext;
        if (dot < 0)
        {
            baseName = name;
            ext = string.Empty;
        }
        else
        {
            if (name.IndexOf('.', dot + 1) >= 0)
            {
                return false; // more than one dot
            }

            baseName = name[..dot];
            ext = name[(dot + 1)..];
        }

        if (baseName.Length is < 1 or > 8 || ext.Length > 3)
        {
            return false;
        }

        return baseName.All(IsValidChar) && ext.All(IsValidChar);
    }

    private static bool IsValidChar(char c) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' || AllowedSpecial.Contains(c);

    /// <summary>Splits a relative host path into its segments, accepting both separator styles.</summary>
    public static string[] Segments(string relativePath) =>
        relativePath.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>True if every segment of the relative path is addressable from DOS without generated short names.</summary>
    public static bool IsDosAddressable(string relativePath) => Segments(relativePath).All(IsValid83);

    /// <summary>Converts a relative host path into an upper-case DOS path (<c>games/doom</c> → <c>GAMES\DOOM</c>).</summary>
    public static string ToDos(string relativePath) =>
        string.Join('\\', Segments(relativePath)).ToUpperInvariant();

    /// <summary>Returns <paramref name="path"/> relative to <paramref name="root"/>, using backslashes.</summary>
    public static string GetRelative(string root, string path)
    {
        var rel = Path.GetRelativePath(root, path);
        return rel.Replace('/', '\\');
    }

    /// <summary>Quotes a host path for a DOSBox command line inside autoexec.</summary>
    public static string Quote(string hostPath) => "\"" + hostPath.Replace("\"", string.Empty) + "\"";

    /// <summary>Turns a folder or file name into a readable title ("monkey_island-2" → "Monkey Island 2").</summary>
    public static string ToTitle(string name)
    {
        var raw = Path.GetFileNameWithoutExtension(name);
        if (string.IsNullOrWhiteSpace(raw) || ParseReleaseName(name).HasDate)
        {
            raw = name; // "A.G.E. (1991)(Coktel Vision)" has no file extension
        }

        raw = ParseReleaseName(raw).Title;

        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];

            // "monkey.island" → "monkey island", but abbreviations stay: "A.G.E.", "Mr. Blobby".
            var dotBetweenWords = c == '.' && i >= 2 && i + 1 < raw.Length
                && char.IsLetterOrDigit(raw[i - 1]) && char.IsLetterOrDigit(raw[i - 2]) && char.IsLetterOrDigit(raw[i + 1]);
            sb.Append(c is '_' or '-' || dotBetweenWords ? ' ' : c);
        }

        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // An all-caps name ("MONKEY2", "THE DIG") is a DOS-style name: title-case every word.
        // A mixed-case name ("My CD Game") is kept as written; only all-lowercase words are capitalised.
        var allCaps = words.All(w => !w.Any(char.IsLower));
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            var uniformCase = w.All(ch => !char.IsLetter(ch) || char.IsUpper(ch)) || w.All(ch => !char.IsLetter(ch) || char.IsLower(ch));
            if (w.Length > 2 && w[..^1].Contains('.'))
            {
                continue; // an abbreviation such as "A.G.E." is kept as written
            }

            if (i > 0 && IsRomanNumeral(w) && uniformCase)
            {
                words[i] = w.ToUpperInvariant();
            }
            else if (allCaps || w.All(ch => !char.IsLetter(ch) || char.IsLower(ch)))
            {
                words[i] = char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant();
            }
        }

        return words.Length == 0 ? raw : string.Join(' ', words);
    }

    private static bool IsRomanNumeral(string w) =>
        w.Length is > 0 and <= 4 && w.ToUpperInvariant().All(c => c is 'I' or 'V' or 'X');

    /// <summary>Makes a string safe to use as a host folder name.</summary>
    public static string SafeFolderName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { ':', '*', '?', '"', '<', '>', '|', '/', '\\' }).ToHashSet();
        var sb = new StringBuilder();
        foreach (var c in title.Trim())
        {
            sb.Append(invalid.Contains(c) ? '_' : c);
        }

        var result = sb.ToString().Trim('.', ' ');
        return string.IsNullOrEmpty(result) ? "Game" : result;
    }

    /// <summary>Returns a folder path under <paramref name="parent"/> that does not exist yet.</summary>
    public static string UniqueFolder(string parent, string name)
    {
        var candidate = Path.Combine(parent, name);
        var n = 2;
        while (Directory.Exists(candidate) || File.Exists(candidate))
        {
            candidate = Path.Combine(parent, $"{name} ({n++})");
        }

        return candidate;
    }
}

/// <summary>A game's name split into its parts. <see cref="HasDate"/> is true when the name had a release date.</summary>
public sealed record ReleaseName(string Title, int? Year, string? Publisher, bool HasDate);
