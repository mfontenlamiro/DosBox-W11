using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Library;

/// <summary>How a game of the repository relates to the library.</summary>
public enum LibraryMatchKind
{
    /// <summary>Not in the library.</summary>
    None,

    /// <summary>This very file or folder was added to the library.</summary>
    SameFiles,

    /// <summary>The same game was added from another copy (recognised as the same game, or same title and year).</summary>
    SameGame,
}

/// <summary>The library game a repository game matches, if any.</summary>
public sealed record LibraryMatch(LibraryMatchKind Kind, Game? Game)
{
    public static readonly LibraryMatch None = new(LibraryMatchKind.None, null);
}

/// <summary>
/// The library, indexed to tell quickly whether a repository game is already in it: by its files, or as the
/// same game added from another copy (same entry of the game database, or the same title and, when both are
/// known, the same year).
/// </summary>
public sealed class LibraryIndex
{
    private readonly Dictionary<string, Game> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Game> _byDatabaseName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Game>> _byTitle = new(StringComparer.Ordinal);

    public LibraryIndex(IEnumerable<Game> games)
    {
        foreach (var g in games)
        {
            foreach (var p in new[] { g.SourcePath, g.GameFolder, g.InstallSourceFolder }
                .Concat(g.CdImages).Concat(g.FloppyImages).Concat(g.InstallImages))
            {
                if (!string.IsNullOrEmpty(p))
                {
                    _byPath.TryAdd(Normalize(p), g);
                }
            }

            if (g.DatabaseName is { Length: > 0 } db)
            {
                _byDatabaseName.TryAdd(db, g);
            }

            var title = DosGameDatabase.NormalizeTitle(g.Title);
            if (title.Length > 0)
            {
                if (!_byTitle.TryGetValue(title, out var list))
                {
                    _byTitle[title] = list = new List<Game>();
                }

                list.Add(g);
            }
        }
    }

    public LibraryMatch Find(RepositoryItem item)
    {
        if (_byPath.TryGetValue(Normalize(item.Path), out var same))
        {
            return new LibraryMatch(LibraryMatchKind.SameFiles, same);
        }

        if (item.Outcome is ImportOutcome.WindowsOnly or ImportOutcome.NoProgram)
        {
            return LibraryMatch.None;
        }

        if (item.DatabaseName is { Length: > 0 } db && _byDatabaseName.TryGetValue(db, out var byDb))
        {
            return new LibraryMatch(LibraryMatchKind.SameGame, byDb);
        }

        if (_byTitle.TryGetValue(DosGameDatabase.NormalizeTitle(item.Title), out var candidates)
            && candidates.FirstOrDefault(g =>
                (item.Year is null || g.Year is null || item.Year == g.Year)
                && (item.DatabaseName is null || g.DatabaseName is null)) is { } byTitle)
        {
            return new LibraryMatch(LibraryMatchKind.SameGame, byTitle);
        }

        return LibraryMatch.None;
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.TrimEnd('\\', '/');
        }
    }
}
