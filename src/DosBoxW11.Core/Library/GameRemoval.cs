using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Library;

/// <summary>What a path on disk is to the game being removed.</summary>
public enum RemovalKind
{
    /// <summary>The folder the game is played from (installed or ready-to-play files).</summary>
    GameFiles,

    /// <summary>Files the game was installed or played from: installer folder, CD and floppy images.</summary>
    Originals,
}

/// <summary>A file or folder that can be deleted with a game, or why it is kept.</summary>
public sealed record RemovalItem(string Path, bool IsFolder, RemovalKind Kind, string? KeptBecause)
{
    public bool CanDelete => KeptBecause is null;
}

/// <summary>
/// Works out which files belong to a game when the user chooses to delete them from disk. It never offers a
/// drive root, the games folder itself, a folder that holds other games of the library, or files that other
/// games use.
/// </summary>
public static class GameRemoval
{
    public static IReadOnlyList<RemovalItem> Plan(Game game, IEnumerable<Game> library, string gamesFolder)
    {
        var others = library.Where(g => !ReferenceEquals(g, game) && g.Id != game.Id).ToList();
        var items = new List<RemovalItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddFolder(string? folder, RemovalKind kind)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder) || !seen.Add(Full(folder)))
            {
                return;
            }

            items.Add(new RemovalItem(folder, true, kind, FolderKeptBecause(folder, others, gamesFolder)));
        }

        void AddFile(string? file, RemovalKind kind)
        {
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file) || !seen.Add(Full(file)))
            {
                return;
            }

            // A file inside a folder that is deleted anyway needs no line of its own.
            if (items.Any(i => i.IsFolder && i.CanDelete && IsInside(file, i.Path)))
            {
                return;
            }

            var usedBy = others.FirstOrDefault(g => Uses(g, file));
            items.Add(new RemovalItem(file, false, kind, usedBy is null ? null : $"also used by {usedBy.Title}"));
        }

        AddFolder(game.GameFolder, RemovalKind.GameFiles);
        AddFolder(game.InstallSourceFolder, RemovalKind.Originals);
        AddFolder(game.CdFolder, RemovalKind.Originals);
        foreach (var image in game.CdImages.Concat(game.InstallImages).Concat(game.FloppyImages))
        {
            AddFile(image, RemovalKind.Originals);
            if (image.EndsWith(".cue", StringComparison.OrdinalIgnoreCase) && File.Exists(image))
            {
                foreach (var data in SafeCueData(image))
                {
                    AddFile(data, RemovalKind.Originals);
                }
            }
        }

        return items;
    }

    private static IEnumerable<string> SafeCueData(string cue)
    {
        try
        {
            return GameImporter.SafeCueFiles(cue).Select(f => System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(cue)!, f))).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Array.Empty<string>();
        }
    }

    private static string? FolderKeptBecause(string folder, IReadOnlyList<Game> others, string gamesFolder)
    {
        var full = Full(folder);
        if (System.IO.Path.GetPathRoot(full) is { } root && Full(root) == full)
        {
            return "it is a whole drive";
        }

        if (!string.IsNullOrWhiteSpace(gamesFolder) && (full == Full(gamesFolder) || IsInside(gamesFolder, full)))
        {
            return "it holds the games folder";
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile) && (full == Full(userProfile) || IsInside(userProfile, full)))
        {
            return "it is a system folder";
        }

        var other = others.FirstOrDefault(g => Paths(g).Any(p => Full(p) == full || IsInside(p, full)));
        return other is null ? null : $"it also holds {other.Title}";
    }

    private static bool Uses(Game g, string file) => Paths(g).Any(p => Full(p) == Full(file) || IsInside(file, p));

    private static IEnumerable<string> Paths(Game g) =>
        new[] { g.GameFolder, g.InstallSourceFolder, g.CdFolder }
            .Concat(g.CdImages).Concat(g.InstallImages).Concat(g.FloppyImages)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!);

    /// <summary>True when <paramref name="path"/> is strictly inside <paramref name="folder"/>.</summary>
    public static bool IsInside(string path, string folder)
    {
        var p = Full(path) + System.IO.Path.DirectorySeparatorChar;
        var f = Full(folder) + System.IO.Path.DirectorySeparatorChar;
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase) && p.Length > f.Length;
    }

    private static string Full(string path)
    {
        try
        {
            return System.IO.Path.GetFullPath(path).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.TrimEnd('\\', '/');
        }
    }
}
