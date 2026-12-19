using System.Text.RegularExpressions;

namespace DosBoxW11.Core.Metadata;

/// <summary>
/// The list of images in the libretro-thumbnails DOS collection, to find a game's artwork by its title even
/// when the file is named a little differently ("Cadaver (1990)", "Day 4, The_ Icarus") or when the game was
/// not recognised in the database.
/// </summary>
public sealed partial class ThumbnailIndex
{
    private readonly Dictionary<ArtworkKind, HashSet<string>> _files = new();
    private readonly Dictionary<ArtworkKind, Dictionary<string, List<string>>> _byKey = new();

    private ThumbnailIndex()
    {
        foreach (var kind in Enum.GetValues<ArtworkKind>())
        {
            _files[kind] = new HashSet<string>(StringComparer.Ordinal);
            _byKey[kind] = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        }
    }

    /// <summary>Number of images listed.</summary>
    public int Count { get; private set; }

    /// <summary>Builds the index from paths such as "Named_Boxarts/Doom.png".</summary>
    public static ThumbnailIndex Parse(IEnumerable<string> paths)
    {
        var index = new ThumbnailIndex();
        foreach (var raw in paths)
        {
            var path = raw.Trim().Trim('"').TrimStart('/');
            var slash = path.IndexOf('/');
            if (slash <= 0 || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ArtworkKind? kind = path[..slash] switch
            {
                "Named_Boxarts" => ArtworkKind.Boxart,
                "Named_Snaps" => ArtworkKind.Snap,
                "Named_Titles" => ArtworkKind.Title,
                _ => null,
            };
            if (kind is null)
            {
                continue;
            }

            var name = path[(slash + 1)..^4];
            if (name.Length == 0 || name.Contains('/'))
            {
                continue;
            }

            index._files[kind.Value].Add(name);
            var key = Key(name);
            if (!index._byKey[kind.Value].TryGetValue(key, out var list))
            {
                index._byKey[kind.Value][key] = list = new List<string>();
            }

            list.Add(name);
            index.Count++;
        }

        return index;
    }

    /// <summary>A comparable form of a title or thumbnail name: "Day 4, The_ Icarus (1994)" → "day 4 icarus".</summary>
    public static string Key(string name)
    {
        var n = name.Replace("_ ", ": ", StringComparison.Ordinal).Replace('_', ' ');
        n = TrailingYear().Replace(n, string.Empty);
        return DosGameDatabase.NormalizeTitle(n);
    }

    /// <summary>The year in a thumbnail name ("Cadaver (1990)" → 1990).</summary>
    private static int? YearOf(string name)
    {
        var m = TrailingYear().Match(name);
        return m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// The file name (without ".png") of the best image of <paramref name="kind"/> for a game, or null.
    /// The database name is tried first, then the title; with several images, the one of the game's year wins.
    /// </summary>
    public string? Find(ArtworkKind kind, string? databaseName, string? title, int? year)
    {
        var files = _files[kind];
        if (databaseName is not null)
        {
            var exact = DosGameDatabase.ThumbnailName(databaseName);
            if (year is int y && files.Contains($"{exact} ({y})"))
            {
                return $"{exact} ({y})";
            }

            if (files.Contains(exact))
            {
                return exact;
            }
        }

        foreach (var name in new[] { databaseName, title })
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var key = Key(DosGameDatabase.DisplayTitle(name));
            if (!_byKey[kind].TryGetValue(key, out var list) && !_byKey[kind].TryGetValue(Key(name), out list))
            {
                continue;
            }

            return list
                .OrderBy(n => year is null ? (YearOf(n) is null ? 0 : 1) : YearOf(n) is int ny ? Math.Abs(ny - year.Value) : 2)
                .ThenBy(n => n.Length)
                .First();
        }

        return null;
    }

    [GeneratedRegex(@"\s*\(((?:19|20)\d{2})\)\s*$")]
    private static partial Regex TrailingYear();
}
