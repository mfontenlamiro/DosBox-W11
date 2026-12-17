using System.Buffers.Binary;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Detection;

/// <summary>What a DOS program most likely is.</summary>
public enum ExecutableRole
{
    Game,
    Installer,
    Setup,
    Utility,
}

/// <summary>A file entry (relative path + size) from a folder or a disc image.</summary>
public sealed record MediaFile(string RelativePath, long Size);

/// <summary>A DOS program found on game media, with a likelihood score for being the main game.</summary>
public sealed record ExecutableCandidate(string RelativePath, long Size, ExecutableRole Role, int Score)
{
    public string FileName => Path.GetFileName(RelativePath.Replace('\\', '/'));

    public override string ToString() => RelativePath;
}

/// <summary>
/// Finds DOS executables on game media and ranks them, so the launcher can pick the main game,
/// the installer and the sound setup program without the user ever seeing a DOS prompt.
/// </summary>
public static class ExecutableScanner
{
    private static readonly string[] ExecutableExtensions = { ".exe", ".com", ".bat" };

    private static readonly HashSet<string> InstallerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "install", "instal", "inst", "installer", "installa", "instalar", "setupcd", "cdinst", "hdinstal", "hdinst",
        "installd", "instgame", "doinst", "goinst",
    };

    private static readonly HashSet<string> SetupNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "setup", "setsound", "sound", "setsnd", "sndsetup", "soundset", "setblast", "setmidi", "setfx", "config",
        "configur", "cfg", "setcfg", "setmusic", "music", "audio", "settings", "options", "setsb", "sbsetup",
        "isetup", "dsetup", "csetup",
    };

    private static readonly HashSet<string> UtilityNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "uninst", "uninstal", "uninstall", "remove", "readme", "read", "readme1", "help", "manual", "info", "order",
        "catalog", "register", "regist", "unzip", "pkunzip", "pkzip", "pkunpak", "lha", "lharc", "arj", "unarj", "rar",
        "unrar", "dos4gw", "dos32a", "pmodew", "pmode", "cwsdpmi", "cwsdstub", "go32", "go32-v2", "exe2coff", "rtm",
        "dpmi16bi", "univbe", "uvconfig", "vesa", "vbe", "mouse", "keyb", "emm386", "himem", "smartdrv", "mscdex",
        "debug", "edit", "more", "loadfix", "mem", "chkdsk", "loadpats", "patch", "update", "upgrade", "fix", "drivers",
        "autorun", "intro", "credits", "browse", "viewer", "view", "list", "lst", "printer", "print",
        "sbtest", "diag", "diagnose", "checkit", "detect", "ipxsetup", "serial", "modem", "sersetup", "nullmod",
        "deice", "unpack", "decomp", "extract", "xtract", "copy", "makeboot", "bootdisk", "mkboot", "memmaker",
    };

    private static readonly HashSet<string> LauncherNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "go", "start", "play", "run", "game", "launch", "begin", "startup", "runme", "rungame", "playgame",
    };

    /// <summary>
    /// Lists DOS executables in a host folder (recursively, up to <paramref name="maxDepth"/> levels).
    /// Windows programs are left out (DOSBox cannot run them) and added to <paramref name="windowsPrograms"/>.
    /// </summary>
    public static IReadOnlyList<ExecutableCandidate> ScanFolder(string folder, int maxDepth = 4, ICollection<string>? windowsPrograms = null)
    {
        var files = new List<MediaFile>();
        Collect(folder, folder, 0, maxDepth, files, windowsPrograms);
        return Rank(files, Path.GetFileName(folder.TrimEnd('\\', '/')));
    }

    /// <summary>
    /// True for Windows programs (a PE file for the Windows GUI, or a Windows NE file). DOS programs,
    /// including DOS-extended ones (LE/LX, COFF), return false.
    /// </summary>
    public static bool IsWindowsProgram(string path)
    {
        if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> header = stackalloc byte[64];
            if (fs.ReadAtLeast(header, 64, throwOnEndOfStream: false) < 64 || header[0] != 'M' || header[1] != 'Z')
            {
                return false;
            }

            var newHeader = BinaryPrimitives.ReadInt32LittleEndian(header[0x3C..]);
            if (newHeader < 64 || newHeader > fs.Length - 0x60)
            {
                return false;
            }

            Span<byte> nh = stackalloc byte[0x60];
            fs.Position = newHeader;
            if (fs.ReadAtLeast(nh, nh.Length, throwOnEndOfStream: false) < nh.Length)
            {
                return false;
            }

            if (nh[0] == 'P' && nh[1] == 'E' && nh[2] == 0 && nh[3] == 0)
            {
                // Optional header subsystem: 2 = Windows GUI. (DOS extenders such as WDOSX use other values.)
                var subsystem = BinaryPrimitives.ReadUInt16LittleEndian(nh[(24 + 68)..]);
                return subsystem == 2;
            }

            // NE executable: target operating system 2 = Windows.
            return nh[0] == 'N' && nh[1] == 'E' && nh[0x36] == 2;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// True for a GOG.com offline installer (setup_*.exe): a Windows program that holds a DOS game with
    /// its own DOSBox setup. It is run on Windows, not in DOSBox.
    /// </summary>
    public static bool IsGogInstaller(string path) =>
        Path.GetFileName(path).StartsWith("setup_", StringComparison.OrdinalIgnoreCase)
        && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && IsWindowsProgram(path);

    private static void Collect(string root, string dir, int depth, int maxDepth, List<MediaFile> files, ICollection<string>? windowsPrograms)
    {
        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFiles(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var file in entries)
        {
            if (!IsExecutable(file))
            {
                continue;
            }

            if (IsWindowsProgram(file))
            {
                windowsPrograms?.Add(DosPath.GetRelative(root, file));
                continue;
            }

            long size;
            try
            {
                size = new FileInfo(file).Length;
            }
            catch (IOException)
            {
                size = 0;
            }

            files.Add(new MediaFile(DosPath.GetRelative(root, file), size));
        }

        if (depth >= maxDepth)
        {
            return;
        }

        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                Collect(root, sub, depth + 1, maxDepth, files, windowsPrograms);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static bool IsExecutable(string path) =>
        ExecutableExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Classifies and ranks executables; the most likely main game comes first.</summary>
    public static IReadOnlyList<ExecutableCandidate> Rank(IEnumerable<MediaFile> files, string? containerName)
    {
        var list = files.Where(f => IsExecutable(f.RelativePath)).ToList();
        var folderKey = NormalizeKey(containerName);
        var candidates = new List<ExecutableCandidate>();

        // If several files share a base name (GAME.BAT + GAME.EXE) prefer the batch file only when it
        // is a launcher; otherwise the EXE.
        foreach (var f in list)
        {
            var fileName = Path.GetFileName(f.RelativePath.Replace('\\', '/'));
            var baseName = Path.GetFileNameWithoutExtension(fileName);
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            var depth = DosPath.Segments(f.RelativePath).Length - 1;

            var role = Classify(baseName, ext);
            var score = 100;

            score += ext switch
            {
                ".exe" => 15,
                ".com" => 8,
                _ => 0,
            };

            // Bigger executables are more likely to be the game itself.
            if (f.Size > 0)
            {
                score += (int)Math.Min(30, Math.Log2(Math.Max(1, f.Size / 1024.0)) * 3);
            }

            score -= depth * 8;

            var key = NormalizeKey(baseName);
            if (folderKey.Length >= 3 && key.Length >= 3)
            {
                if (key == folderKey)
                {
                    score += 45;
                }
                else if (folderKey.StartsWith(key, StringComparison.Ordinal) || key.StartsWith(folderKey, StringComparison.Ordinal))
                {
                    score += 30;
                }
                else if (key.Length >= 4 && folderKey.Contains(key[..4], StringComparison.Ordinal))
                {
                    score += 15;
                }
            }

            if (ext == ".bat" && LauncherNames.Contains(baseName))
            {
                score += 45;
            }

            score += role switch
            {
                ExecutableRole.Game => 0,
                ExecutableRole.Setup => -60,
                ExecutableRole.Installer => -80,
                _ => -120,
            };

            candidates.Add(new ExecutableCandidate(f.RelativePath, f.Size, role, score));
        }

        return candidates
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static ExecutableRole Classify(string baseName, string ext)
    {
        if (ext == ".bat" && LauncherNames.Contains(baseName))
        {
            return ExecutableRole.Game;
        }

        if (InstallerNames.Contains(baseName) || baseName.StartsWith("install", StringComparison.OrdinalIgnoreCase))
        {
            return ExecutableRole.Installer;
        }

        if (SetupNames.Contains(baseName) || baseName.StartsWith("setup", StringComparison.OrdinalIgnoreCase)
            || baseName.StartsWith("setsnd", StringComparison.OrdinalIgnoreCase)
            || baseName.StartsWith("sound", StringComparison.OrdinalIgnoreCase))
        {
            return ExecutableRole.Setup;
        }

        if (UtilityNames.Contains(baseName) || baseName.StartsWith("uninst", StringComparison.OrdinalIgnoreCase)
            || baseName.StartsWith("readme", StringComparison.OrdinalIgnoreCase))
        {
            return ExecutableRole.Utility;
        }

        return ExecutableRole.Game;
    }

    private static string NormalizeKey(string? s) =>
        new string((s ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>Best guess for the main game executable, or null.</summary>
    public static ExecutableCandidate? BestGame(IEnumerable<ExecutableCandidate> candidates)
    {
        var list = candidates as IReadOnlyCollection<ExecutableCandidate> ?? candidates.ToList();

        // Prefer real game programs; if every program looks like a utility, still offer the best of them
        // (installers and setup programs are never proposed as the game).
        return list.FirstOrDefault(c => c.Role == ExecutableRole.Game)
               ?? list.Where(c => c.Role == ExecutableRole.Utility).OrderByDescending(c => c.Score).FirstOrDefault();
    }

    /// <summary>Best guess for the installer, or null.</summary>
    public static ExecutableCandidate? BestInstaller(IEnumerable<ExecutableCandidate> candidates)
    {
        var list = candidates.ToList();
        return list.Where(c => c.Role == ExecutableRole.Installer)
                   .OrderBy(c => DosPath.Segments(c.RelativePath).Length)
                   .ThenByDescending(c => c.Score)
                   .FirstOrDefault()
               // Some media only ship SETUP.EXE as the installer.
               ?? list.Where(c => c.Role == ExecutableRole.Setup && DosPath.Segments(c.RelativePath).Length == 1)
                      .FirstOrDefault();
    }

    /// <summary>Best guess for the sound/configuration utility, or null.</summary>
    public static ExecutableCandidate? BestSetup(IEnumerable<ExecutableCandidate> candidates) =>
        candidates.Where(c => c.Role == ExecutableRole.Setup)
                  .OrderBy(c => DosPath.Segments(c.RelativePath).Length)
                  .ThenByDescending(c => c.Score)
                  .FirstOrDefault();
}
