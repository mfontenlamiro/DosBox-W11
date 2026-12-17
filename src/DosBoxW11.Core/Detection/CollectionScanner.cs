using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Detection;

/// <summary>One game found inside a folder of games.</summary>
public sealed record CollectionEntry(string Path, SourceKind Kind)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/'));
}

/// <summary>
/// Finds the individual games in a folder that holds many of them (for example <c>D:\Games\PC Games</c>):
/// game folders, ZIP archives, CD images and floppy-disk sets, also inside category sub-folders.
/// </summary>
public static class CollectionScanner
{
    /// <summary>Sub-folder names that are parts of one game rather than separate games.</summary>
    private static readonly HashSet<string> PartNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cd", "cd1", "cd2", "cd3", "cd4", "cdrom", "cd-rom", "disc", "disc1", "disc2", "disk", "disk1", "disk2", "disk3",
        "disks", "floppy", "floppies", "install", "installer", "setup", "data", "sound", "sounds", "music", "midi",
        "drivers", "driver", "utils", "utilities", "util", "tools", "save", "saves", "savegame", "savegames", "bin",
        "docs", "doc", "manual", "manuals", "extras", "extra", "goodies", "bonus", "gfx", "sfx", "maps", "levels",
        "mods", "patch", "patches", "fix", "iso", "images", "img", "program", "prg", "dos", "dosbox", "game", "editor",
        "tools", "addon", "addons", "expansion", "mission", "missions", "scenarios", "movies", "video", "videos",
        "speech", "voice", "lang", "language", "english", "data1", "data2", "res", "resource", "resources", "__support",
    };

    private const int MaxDepth = 3;

    /// <summary>True when <paramref name="folder"/> is a folder of several games rather than one game.</summary>
    public static bool IsCollection(string folder, CancellationToken ct = default) =>
        Directory.Exists(folder) && !LooksLikeGame(folder) && FindGames(folder, ct).Count >= 2;

    /// <summary>Lists the games in a folder of games, in natural name order.</summary>
    public static IReadOnlyList<CollectionEntry> FindGames(string root, CancellationToken ct = default)
    {
        var result = new List<CollectionEntry>();
        if (Directory.Exists(root))
        {
            Visit(root, 0, result, ct);
        }

        return result;
    }

    private static void Visit(string dir, int depth, List<CollectionEntry> result, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        AddLooseFiles(dir, result);

        foreach (var sub in SafeDirectories(dir).OrderBy(d => d, NaturalStringComparer.Instance))
        {
            var name = Path.GetFileName(sub);
            if (name.StartsWith('.') || name.StartsWith('$') || name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (LooksLikeGame(sub))
            {
                result.Add(new CollectionEntry(sub, SourceKind.Folder));
            }
            else if (depth < MaxDepth)
            {
                Visit(sub, depth + 1, result, ct);
            }
        }
    }

    /// <summary>ZIP archives, CD images and floppy sets lying directly in a folder of games.</summary>
    private static void AddLooseFiles(string dir, List<CollectionEntry> result)
    {
        var files = SafeFiles(dir).OrderBy(f => f, NaturalStringComparer.Instance).ToList();
        var sheets = files
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cue" or ".ins")
            .Select(f => Path.Combine(dir, Path.GetFileNameWithoutExtension(f)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var floppySets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".zip")
            {
                result.Add(new CollectionEntry(file, SourceKind.Archive));
            }
            else if (ext is ".bin" or ".gog" && sheets.Contains(Path.Combine(dir, Path.GetFileNameWithoutExtension(file))))
            {
                // data file of a .cue / .ins sheet
            }
            else if (DiscImageReader.IsFloppyImage(file))
            {
                if (floppySets.Add(GameImporter.StripDiskSuffix(Path.GetFileNameWithoutExtension(file))))
                {
                    result.Add(new CollectionEntry(file, SourceKind.FloppyImage));
                }
            }
            else if (ext is ".iso" or ".cue" or ".ins" or ".chd" || (ext is ".img" or ".bin" && DiscImageReader.IsCdImage(file)))
            {
                result.Add(new CollectionEntry(file, SourceKind.CdImage));
            }
        }
    }

    /// <summary>
    /// A folder is one game when it has DOS programs or a GOG.com game file at its top level, or when its
    /// programs sit in a single sub-folder or only in sub-folders that are parts of a game (CD, INSTALL, DATA…).
    /// </summary>
    public static bool LooksLikeGame(string dir)
    {
        var files = SafeFiles(dir).ToList();
        if (files.Any(f => ExecutableScanner.IsExecutable(f))
            || files.Any(f => Path.GetFileName(f).StartsWith("goggame-", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var withPrograms = SafeDirectories(dir).Where(d => HasProgram(d, 3)).ToList();
        if (withPrograms.Count == 0)
        {
            return false;
        }

        // Loose disc images or archives next to program folders: treat as a collection.
        if (withPrograms.Count == 1)
        {
            return !files.Any(f => Path.GetExtension(f).Equals(".zip", StringComparison.OrdinalIgnoreCase));
        }

        return withPrograms.All(d => PartNames.Contains(Path.GetFileName(d)));
    }

    private static bool HasProgram(string dir, int depth)
    {
        if (SafeFiles(dir).Any(ExecutableScanner.IsExecutable))
        {
            return true;
        }

        return depth > 0 && SafeDirectories(dir).Any(d => HasProgram(d, depth - 1));
    }

    /// <summary>True when a library game already uses this path (as its folder, install source or image).</summary>
    public static bool IsInLibrary(CollectionEntry entry, IEnumerable<Game> games)
    {
        var path = Normalize(entry.Path);
        foreach (var g in games)
        {
            if (Same(g.GameFolder) || Same(g.InstallSourceFolder) || g.CdImages.Any(Same) || g.FloppyImages.Any(Same) || g.InstallImages.Any(Same))
            {
                return true;
            }
        }

        return false;

        bool Same(string? p) => !string.IsNullOrEmpty(p) && Normalize(p) == path;
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd('\\', '/').ToUpperInvariant();
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.ToUpperInvariant();
        }
    }

    private static IEnumerable<string> SafeFiles(string dir)
    {
        try
        {
            return Directory.EnumerateFiles(dir).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> SafeDirectories(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// GOG.com sells DOS and Windows games with the same kind of installer. One holds a DOS game when the
    /// game came out before 1998, or when the DOS game database knows it from about the same year.
    /// An unknown year is given the benefit of the doubt.
    /// </summary>
    public static bool GogInstallerHoldsDosGame(int? year, GameMatch? match) =>
        GogInstallerHoldsDosGame(year, match is not null, match?.Year);

    public static bool GogInstallerHoldsDosGame(int? year, bool inDosDatabase, int? databaseYear)
    {
        year ??= databaseYear;
        if (year is null or <= 1997)
        {
            return true;
        }

        return inDosDatabase && databaseYear is { } dbYear && Math.Abs(dbYear - year.Value) <= 1;
    }

    /// <summary>
    /// Upgrades a library entry added before GOG.com installers were recognised: its setup_*.exe was taken
    /// for a DOS installer. Returns true when the entry changed.
    /// </summary>
    public static bool UpgradeGogInstaller(Game g)
    {
        if (g.Status != GameStatus.NeedsInstall || g.WindowsInstaller || string.IsNullOrEmpty(g.InstallSourceFolder)
            || g.InstallerExecutable is null || !Path.GetFileName(g.InstallerExecutable).StartsWith("setup_", StringComparison.OrdinalIgnoreCase)
            || !ExecutableScanner.IsGogInstaller(Path.Combine(g.InstallSourceFolder, g.InstallerExecutable)))
        {
            return false;
        }

        var (_, year) = DosPath.SplitYear(Path.GetFileName(g.InstallSourceFolder.TrimEnd('\\', '/')));
        var (title, titleYear) = DosPath.SplitYear(g.Title);
        g.Title = title;
        year ??= titleYear;
        g.WindowsInstaller = true;
        g.CdFolder = null;
        g.AutoInstallFailed = false;
        g.AutoInstallNote = null;
        g.IsWindowsGame = !GogInstallerHoldsDosGame(year, g.DatabaseName is not null, g.DatabaseName is null ? null : g.Year);
        g.Year ??= year;
        return true;
    }

    /// <summary>What adding a game automatically will give, before anything is added.</summary>
    public static ImportOutcome Predict(ImportAnalysis a, IdentifyResult? identity = null)
    {
        var install = a.NeedsInstall || (a.SuggestedGame is null && a.ImportedConfig is null);
        if (!install)
        {
            return ImportOutcome.Ready;
        }

        if (a.SuggestedInstaller is not null)
        {
            return ImportOutcome.NeedsInstall;
        }

        if (a.GogInstaller is not null)
        {
            return GogInstallerHoldsDosGame(a.YearInName, identity?.Confident) ? ImportOutcome.NeedsInstall : ImportOutcome.WindowsOnly;
        }

        return a.WindowsPrograms.Count > 0 ? ImportOutcome.WindowsOnly : ImportOutcome.NoProgram;
    }

    /// <summary>
    /// Builds a library entry without asking anything: the identified title, the best program, and
    /// "needs installing" when only an installer was found. Returns null when nothing playable was found.
    /// </summary>
    public static Game? CreateAutomatically(ImportAnalysis a, IdentifyResult identity, string gamesFolder, ISet<string> reservedFolders)
    {
        var match = identity.Confident;
        var title = match?.Title ?? a.SuggestedTitle;

        // The identifying file is usually the main program.
        var exe = a.SuggestedGame;
        if (match?.MatchedFile is { } file
            && a.Candidates.FirstOrDefault(c => c.FileName.Equals(file, StringComparison.OrdinalIgnoreCase) && c.Role is ExecutableRole.Game or ExecutableRole.Utility) is { } matched)
        {
            exe = matched;
        }

        var install = a.NeedsInstall || (exe is null && a.ImportedConfig is null);
        if (install && a.SuggestedInstaller is null
            && (a.GogInstaller is null || !GogInstallerHoldsDosGame(a.YearInName, match)))
        {
            return null;
        }

        string gameFolder;
        if (install || a.Kind != SourceKind.Folder)
        {
            gameFolder = DosPath.UniqueFolder(gamesFolder, DosPath.SafeFolderName(title));
            var n = 2;
            var baseFolder = gameFolder;
            while (!reservedFolders.Add(gameFolder))
            {
                gameFolder = $"{baseFolder} ({n++})";
            }
        }
        else
        {
            gameFolder = a.SourcePath;
        }

        var game = GameImporter.CreateGame(a, title, gameFolder, install,
            install ? null : exe?.RelativePath,
            a.SuggestedSetup?.RelativePath,
            a.SuggestedInstaller?.RelativePath);
        if (match is not null)
        {
            GameIdentifier.Apply(game, match, replaceTitle: false);
        }

        return game;
    }
}

/// <summary>What happens to a game found in a folder of games.</summary>
public enum ImportOutcome
{
    /// <summary>A program that starts the game was found: it is ready to play.</summary>
    Ready,

    /// <summary>Only an installer was found: the game has to be installed first.</summary>
    NeedsInstall,

    /// <summary>No game program and no installer: it cannot be added.</summary>
    NoProgram,

    /// <summary>Only Windows programs: a Windows game, which DOSBox cannot run.</summary>
    WindowsOnly,
}
