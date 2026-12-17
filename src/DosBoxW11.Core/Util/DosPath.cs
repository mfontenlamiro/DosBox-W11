using System.Text;
using System.Text.RegularExpressions;

namespace DosBoxW11.Core.Util;

/// <summary>Helpers for DOS 8.3 file names and host/DOS path conversion.</summary>
public static class DosPath
{
    private const string AllowedSpecial = "!#$%&'()-@^_`{}~";

    /// <summary>A release date at the end of a name: "(1996)", "(March 1994)", "(January 29, 1996)".</summary>
    private static readonly Regex TrailingDate = new(
        @"\s*[\(\[]\s*(?:[A-Za-z]+\.?\s+)?(?:\d{1,2}(?:st|nd|rd|th)?,?\s+)?((?:19|20)\d{2})\s*[\)\]]\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Splits a release date off the end of a name ("Doom (December 10, 1993)" → "Doom", 1993).</summary>
    public static (string Name, int? Year) SplitYear(string name)
    {
        var m = TrailingDate.Match(name);
        if (!m.Success || m.Index == 0)
        {
            return (name, null);
        }

        return (name[..m.Index].TrimEnd(), int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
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
        if (string.IsNullOrWhiteSpace(raw) || SplitYear(name).Year is not null)
        {
            raw = name;
        }

        raw = SplitYear(raw).Name;

        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw)
        {
            sb.Append(c is '_' or '-' or '.' ? ' ' : c);
        }

        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // An all-caps name ("MONKEY2", "THE DIG") is a DOS-style name: title-case every word.
        // A mixed-case name ("My CD Game") is kept as written; only all-lowercase words are capitalised.
        var allCaps = words.All(w => !w.Any(char.IsLower));
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            var uniformCase = w.All(ch => !char.IsLetter(ch) || char.IsUpper(ch)) || w.All(ch => !char.IsLetter(ch) || char.IsLower(ch));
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
