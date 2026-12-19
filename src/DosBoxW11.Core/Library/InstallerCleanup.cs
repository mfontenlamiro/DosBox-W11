using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Library;

/// <summary>What was done with a game's installer files after it was installed.</summary>
public enum InstallerCleanupResult
{
    /// <summary>The installer files were not extracted by the launcher (or are gone): nothing was done.</summary>
    None,

    /// <summary>The installer files were deleted.</summary>
    Deleted,

    /// <summary>The game plays from its CD, so the CD's files were moved into the game folder (as "CD").</summary>
    KeptAsCd,
}

/// <summary>
/// Removes the installer files the launcher extracted from a ZIP or 7z game once the game is installed.
/// Games that still read data from their CD while playing (a small install from a big CD) keep the CD's
/// files, moved into the game's own folder.
/// </summary>
public static class InstallerCleanup
{
    /// <summary>A CD smaller than this is copied whole by its installer.</summary>
    private const long SmallCd = 50L * 1024 * 1024;

    /// <summary>
    /// True when the installed game is a small part of a big CD: it reads the rest from the CD while playing.
    /// </summary>
    public static bool PlaysFromCd(Game game, long sourceSize, long installedSize) =>
        game.InstallMedia == InstallMediaKind.CdRom && sourceSize > SmallCd && installedSize < sourceSize * 0.4;

    /// <summary>The folder of installer files the launcher extracted for this game, or null.</summary>
    public static string? ExtractedInstallerFolder(Game game, string installersFolder)
    {
        var folder = game.InstallSourceFolder;
        if (string.IsNullOrEmpty(folder) && game.InstallImages.Count > 0)
        {
            folder = TopFolderUnder(game.InstallImages[0], installersFolder);
        }

        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return null;
        }

        return TopFolderUnder(folder, installersFolder);
    }

    /// <summary>Deletes (or, for games that play from their CD, moves into the game folder) the installer files.</summary>
    public static InstallerCleanupResult Run(Game game, string installersFolder)
    {
        var folder = ExtractedInstallerFolder(game, installersFolder);
        if (folder is null || IsInside(game.GameFolder, folder))
        {
            return InstallerCleanupResult.None;
        }

        var sourceSize = SizeOf(folder);
        var installedSize = SizeOf(game.GameFolder);
        if (PlaysFromCd(game, sourceSize, installedSize))
        {
            var cd = UniqueFolder(Path.Combine(game.GameFolder, "CD"));
            Directory.Move(folder, cd);
            Remap(game, folder, cd);
            if (game.CdImages.Count == 0 && game.InstallImages.Count == 0)
            {
                game.CdFolder = cd; // the CD's files, mounted as D: while playing
            }

            DeleteIfEmpty(installersFolder);
            return InstallerCleanupResult.KeptAsCd;
        }

        Directory.Delete(folder, recursive: true);
        game.InstallSourceFolder = null;
        game.InstallImages = game.InstallImages.Where(p => !IsInside(p, folder)).ToList();
        game.CdImages = game.CdImages.Where(p => !IsInside(p, folder)).ToList();
        game.FloppyImages = game.FloppyImages.Where(p => !IsInside(p, folder)).ToList();
        if (game.CdFolder is not null && IsInside(game.CdFolder, folder))
        {
            game.CdFolder = null;
        }

        DeleteIfEmpty(installersFolder);
        return InstallerCleanupResult.Deleted;
    }

    private static void Remap(Game game, string from, string to)
    {
        string Map(string p) => IsInside(p, from) ? to + p[from.TrimEnd('\\', '/').Length..] : p;
        game.InstallSourceFolder = game.InstallSourceFolder is null ? null : Map(game.InstallSourceFolder);
        game.CdFolder = game.CdFolder is null ? null : Map(game.CdFolder);
        game.InstallImages = game.InstallImages.Select(Map).ToList();
        game.CdImages = game.CdImages.Select(Map).ToList();
        game.FloppyImages = game.FloppyImages.Select(Map).ToList();
    }

    /// <summary>The folder directly inside <paramref name="root"/> that holds <paramref name="path"/>, or null.</summary>
    private static string? TopFolderUnder(string path, string root)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\', '/');
        var r = Path.GetFullPath(root).TrimEnd('\\', '/');
        if (!full.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = full[(r.Length + 1)..];
        var slash = rest.IndexOf(Path.DirectorySeparatorChar);
        return Path.Combine(r, slash < 0 ? rest : rest[..slash]);
    }

    private static bool IsInside(string path, string folder)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\', '/');
        var f = Path.GetFullPath(folder).TrimEnd('\\', '/');
        return p.Equals(f, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static long SizeOf(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        try
        {
            return new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static string UniqueFolder(string path)
    {
        var candidate = path;
        var n = 2;
        while (Directory.Exists(candidate) || File.Exists(candidate))
        {
            candidate = $"{path} ({n++})";
        }

        return candidate;
    }

    private static void DeleteIfEmpty(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (IOException)
        {
        }
    }
}
