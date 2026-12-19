using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Detection;

/// <summary>Kind of source the user added.</summary>
public enum SourceKind
{
    Folder,
    Archive,
    CdImage,
    FloppyImage,
}

/// <summary>What the importer found in a source, used to pre-fill the "Add game" dialog.</summary>
public sealed class ImportAnalysis
{
    public required string SourcePath { get; init; }

    public required SourceKind Kind { get; init; }

    public string SuggestedTitle { get; set; } = "New game";

    /// <summary>Programs found on the media (ranked, most likely game first).</summary>
    public IReadOnlyList<ExecutableCandidate> Candidates { get; set; } = Array.Empty<ExecutableCandidate>();

    public ExecutableCandidate? SuggestedGame { get; set; }

    public ExecutableCandidate? SuggestedSetup { get; set; }

    public ExecutableCandidate? SuggestedInstaller { get; set; }

    /// <summary>True if the media should be installed before playing.</summary>
    public bool NeedsInstall { get; set; }

    /// <summary>Configuration imported from a GOG.com release or an existing dosbox .conf.</summary>
    public ImportedConfig? ImportedConfig { get; set; }

    /// <summary>CD images found inside a folder (mounted as D: when playing).</summary>
    public List<string> CdImages { get; } = new();

    /// <summary>Floppy images found inside a folder.</summary>
    public List<string> FloppyImages { get; } = new();

    public string? CoverImage { get; set; }

    /// <summary>Windows programs found (DOSBox cannot run them).</summary>
    public List<string> WindowsPrograms { get; } = new();

    /// <summary>A GOG.com offline installer (a Windows program that installs a DOS game), relative to the source.</summary>
    public string? GogInstaller { get; set; }

    /// <summary>Release year found in the folder or file name ("Doom (December 10, 1993)").</summary>
    public int? YearInName { get; set; }

    /// <summary>Programs and disk images inside a ZIP archive (with their CRC), for identification before extracting.</summary>
    public List<Metadata.HostFile> ArchiveFiles { get; } = new();

    public InstallMediaKind InstallMedia { get; set; } = InstallMediaKind.CdRom;
}

/// <summary>Analyses folders, archives and disc images and turns them into library entries.</summary>
public static class GameImporter
{
    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" };

    private static readonly string[] CoverNames = { "cover", "folder", "box", "boxart", "front", "poster", "title", "art" };

    private static readonly string[] InstallArchiveExtensions =
        { ".cab", ".lzh", ".lha", ".arj", ".z", ".rar", ".zip", ".pak", ".001", ".1", ".dsk", ".ins" };

    public static SourceKind? Classify(string path)
    {
        if (Directory.Exists(path))
        {
            return SourceKind.Folder;
        }

        if (!File.Exists(path))
        {
            return null;
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (GameArchive.IsGameArchive(path))
        {
            return SourceKind.Archive;
        }

        if (DiscImageReader.IsFloppyImage(path))
        {
            return SourceKind.FloppyImage;
        }

        if (DiscImageReader.IsCdImage(path) || ext is ".bin" or ".gog")
        {
            return SourceKind.CdImage;
        }

        if (ExecutableScanner.IsExecutable(path))
        {
            return SourceKind.Folder; // a program inside a folder: import its folder
        }

        return null;
    }

    /// <summary>Analyses any supported source. For archives, call <see cref="ExtractArchiveAsync"/> first and analyse the folder.</summary>
    public static ImportAnalysis Analyze(string path)
    {
        var kind = Classify(path) ?? throw new NotSupportedException($"'{Path.GetFileName(path)}' is not a folder, ZIP archive or disc image.");
        return kind switch
        {
            SourceKind.Folder => AnalyzeFolder(File.Exists(path) ? Path.GetDirectoryName(path)! : path),
            SourceKind.CdImage => AnalyzeCdImage(path),
            SourceKind.FloppyImage => AnalyzeFloppy(path),
            _ => throw new NotSupportedException("Extract archives before analysing them."),
        };
    }

    public static ImportAnalysis AnalyzeFolder(string folder)
    {
        var a = new ImportAnalysis
        {
            SourcePath = folder,
            Kind = SourceKind.Folder,
            SuggestedTitle = DosPath.ToTitle(Path.GetFileName(folder.TrimEnd('\\', '/'))),
        };

        a.ImportedConfig = DosBoxConfImporter.TryImportGog(folder);
        if (!string.IsNullOrWhiteSpace(a.ImportedConfig?.Title))
        {
            a.SuggestedTitle = a.ImportedConfig!.Title!;
        }

        a.Candidates = ExecutableScanner.ScanFolder(folder, windowsPrograms: a.WindowsPrograms);
        a.SuggestedGame = ExecutableScanner.BestGame(a.Candidates);
        a.SuggestedSetup = ExecutableScanner.BestSetup(a.Candidates);
        a.SuggestedInstaller = ExecutableScanner.BestInstaller(a.Candidates);

        FindImages(folder, a);
        a.CoverImage = FindCover(folder);

        a.YearInName = DosPath.SplitYear(Path.GetFileName(folder.TrimEnd('\\', '/'))).Year;
        if (a.ImportedConfig is null && a.SuggestedGame is null)
        {
            // GOG.com offline installers: setup_*.exe at the top of the folder; the biggest is the game itself.
            a.GogInstaller = a.WindowsPrograms
                .Where(p => !p.Contains('\\') && ExecutableScanner.IsGogInstaller(Path.Combine(folder, p)))
                .OrderByDescending(p => SafeLength(Path.Combine(folder, p)))
                .FirstOrDefault();
            if (a.GogInstaller is not null)
            {
                a.NeedsInstall = true;
            }
        }

        if (a.ImportedConfig is null && a.SuggestedInstaller is not null && a.SuggestedInstaller.Role == ExecutableRole.Installer)
        {
            var installerOnly = a.SuggestedGame is null || HasInstallArchives(folder);
            a.NeedsInstall = installerOnly;
            a.InstallMedia = LooksLikeFloppySet(folder) ? InstallMediaKind.Floppy : InstallMediaKind.CdRom;
        }

        return a;
    }

    /// <summary>
    /// Predicts what a game archive (ZIP or 7z) holds from its file list, without extracting it. Used to preview a
    /// folder of games; the archive is extracted and analysed properly when the game is added.
    /// </summary>
    public static ImportAnalysis AnalyzeArchive(string zipPath)
    {
        var a = new ImportAnalysis
        {
            SourcePath = zipPath,
            Kind = SourceKind.Archive,
            SuggestedTitle = DosPath.ToTitle(Path.GetFileNameWithoutExtension(zipPath)),
        };

        var entries = GameArchive.List(zipPath).Where(e => !e.IsFolder).ToList();
        var prefix = CommonTopFolder(entries.Select(e => e.Name));
        var files = new List<MediaFile>();
        var installArchives = false;
        var diskFolders = false;
        foreach (var e in entries)
        {
            var name = e.Name;
            if (prefix is not null)
            {
                name = name[prefix.Length..];
            }

            var rel = name.Replace('/', '\\');
            var depth = name.Count(c => c == '/');
            if (depth <= 4 && ExecutableScanner.IsExecutable(name))
            {
                files.Add(new MediaFile(rel, e.Size));
            }

            if (depth <= 3 && (ExecutableScanner.IsExecutable(name) || DiscImageReader.IsFloppyImage(name)))
            {
                a.ArchiveFiles.Add(new Metadata.HostFile(rel, e.Size, null, e.Crc));
            }

            installArchives |= InstallArchiveExtensions.Contains(Path.GetExtension(name).ToLowerInvariant());
            diskFolders |= depth >= 1 && name.StartsWith("disk", StringComparison.OrdinalIgnoreCase);
        }

        a.Candidates = ExecutableScanner.Rank(files, Path.GetFileNameWithoutExtension(zipPath));
        a.SuggestedGame = ExecutableScanner.BestGame(a.Candidates);
        a.SuggestedSetup = ExecutableScanner.BestSetup(a.Candidates);
        a.SuggestedInstaller = ExecutableScanner.BestInstaller(a.Candidates);
        if (a.SuggestedInstaller is { Role: ExecutableRole.Installer })
        {
            a.NeedsInstall = a.SuggestedGame is null || installArchives;
            a.InstallMedia = diskFolders ? InstallMediaKind.Floppy : InstallMediaKind.CdRom;
        }

        return a;
    }

    public static ImportAnalysis AnalyzeCdImage(string image)
    {
        var a = new ImportAnalysis
        {
            SourcePath = image,
            Kind = SourceKind.CdImage,
            SuggestedTitle = DosPath.ToTitle(Path.GetFileNameWithoutExtension(image)),
            InstallMedia = InstallMediaKind.CdRom,
        };

        var mountable = PreferCueSheet(image);
        a.CdImages.Add(mountable);
        var files = DiscImageReader.ListFiles(mountable);
        a.Candidates = ExecutableScanner.Rank(files, Path.GetFileNameWithoutExtension(image));
        a.SuggestedGame = ExecutableScanner.BestGame(a.Candidates);
        a.SuggestedSetup = ExecutableScanner.BestSetup(a.Candidates);
        a.SuggestedInstaller = ExecutableScanner.BestInstaller(a.Candidates);

        // A CD almost always needs installing; when no installer is visible the game may run from the disc.
        a.NeedsInstall = a.SuggestedInstaller is not null || a.SuggestedGame is null;
        a.CoverImage = FindCover(Path.GetDirectoryName(image) ?? string.Empty);
        return a;
    }

    public static ImportAnalysis AnalyzeFloppy(string image)
    {
        var a = new ImportAnalysis
        {
            SourcePath = image,
            Kind = SourceKind.FloppyImage,
            SuggestedTitle = DosPath.ToTitle(StripDiskSuffix(Path.GetFileNameWithoutExtension(image))),
            InstallMedia = InstallMediaKind.Floppy,
        };

        // Pick up sibling disks of a multi-disk set (GAME1.IMG, GAME2.IMG / Disk 1, Disk 2 ...).
        var dir = Path.GetDirectoryName(image) ?? string.Empty;
        var stem = StripDiskSuffix(Path.GetFileNameWithoutExtension(image));
        var siblings = Directory.EnumerateFiles(dir)
            .Where(DiscImageReader.IsFloppyImage)
            .Where(f => StripDiskSuffix(Path.GetFileNameWithoutExtension(f)).Equals(stem, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, NaturalStringComparer.Instance)
            .ToList();
        if (!siblings.Contains(image))
        {
            siblings.Insert(0, image);
        }

        a.FloppyImages.AddRange(siblings);
        a.Candidates = ExecutableScanner.Rank(DiscImageReader.ListFloppyFiles(siblings[0]), stem);
        a.SuggestedGame = ExecutableScanner.BestGame(a.Candidates);
        a.SuggestedSetup = ExecutableScanner.BestSetup(a.Candidates);
        a.SuggestedInstaller = ExecutableScanner.BestInstaller(a.Candidates);
        a.NeedsInstall = a.SuggestedInstaller is not null || siblings.Count > 1;
        a.CoverImage = FindCover(dir);
        return a;
    }

    /// <summary>
    /// Creates the library entry. <paramref name="gameFolder"/> is the folder mounted as C: (for installs:
    /// the empty target folder; for ready folders: the folder itself).
    /// </summary>
    public static Game CreateGame(ImportAnalysis a, string title, string gameFolder, bool install,
        string? executable, string? setupExecutable, string? installerExecutable)
    {
        var game = new Game
        {
            Title = string.IsNullOrWhiteSpace(title) ? a.SuggestedTitle : title.Trim(),
            GameFolder = gameFolder,
            SourcePath = a.SourcePath,
            CoverImage = a.CoverImage,
            SetupExecutable = setupExecutable,
        };

        // "Captive (1990)(Mindscape Inc)": keep the year and publisher the name gives.
        var sourceName = a.Kind == SourceKind.Folder
            ? Path.GetFileName(a.SourcePath.TrimEnd('\\', '/'))
            : StripDiskSuffix(Path.GetFileNameWithoutExtension(a.SourcePath));
        var release = DosPath.ParseReleaseName(sourceName);
        if (!release.HasDate && Path.GetExtension(a.SourcePath).Length > 0)
        {
            release = DosPath.ParseReleaseName(Path.GetFileName(a.SourcePath)); // "A.G.E. (1991)(Coktel Vision)"
        }

        game.Year ??= release.Year;
        game.Publisher ??= release.Publisher;

        switch (a.Kind)
        {
            case SourceKind.CdImage:
                game.CdImages.AddRange(a.CdImages);
                if (install)
                {
                    game.InstallImages.AddRange(a.CdImages);
                }

                break;
            case SourceKind.FloppyImage:
                if (install)
                {
                    game.InstallImages.AddRange(a.FloppyImages);
                }
                else
                {
                    game.FloppyImages.AddRange(a.FloppyImages);
                }

                break;
            default:
                game.CdImages.AddRange(a.CdImages);
                game.FloppyImages.AddRange(a.FloppyImages);
                if (install)
                {
                    game.InstallSourceFolder = a.SourcePath;
                    if (a.InstallMedia == InstallMediaKind.CdRom)
                    {
                        // Keep the "CD" available while playing; many CD games read data from it.
                        game.CdFolder = a.SourcePath;
                    }
                }

                break;
        }

        game.InstallMedia = a.InstallMedia;

        if (install)
        {
            game.Status = GameStatus.NeedsInstall;
            game.InstallerExecutable = installerExecutable;
            game.Executable = null;
            if (a.GogInstaller is not null && (installerExecutable is null || installerExecutable == a.GogInstaller))
            {
                game.InstallerExecutable = a.GogInstaller;
                game.WindowsInstaller = true;
                game.CdFolder = null;
            }
        }
        else
        {
            game.Status = GameStatus.Ready;
            game.Executable = executable;
            if (a.Kind is SourceKind.CdImage or SourceKind.FloppyImage && executable is not null && !executable.Contains(':'))
            {
                // Program runs straight from the disc / disk.
                var drive = a.Kind == SourceKind.CdImage ? "D" : "A";
                game.Executable = drive + ":\\" + executable;
                if (setupExecutable is not null && !setupExecutable.Contains(':'))
                {
                    game.SetupExecutable = drive + ":\\" + setupExecutable;
                }
            }
        }

        if (a.ImportedConfig is { } imported)
        {
            game.CustomAutoexec = imported.Autoexec.ToList();
            if (imported.HasSettings)
            {
                game.CustomSettings = imported.Settings;
            }
        }

        return game;
    }

    /// <summary>
    /// Cleans up the title of a game added with its full release name ("Captive (1990)(Mindscape Inc)" →
    /// "Captive", 1990, Mindscape Inc). Returns true if the game changed and should be looked up again.
    /// </summary>
    public static bool CleanReleaseName(Game game)
    {
        var release = DosPath.ParseReleaseName(game.Title);
        if (!release.HasDate)
        {
            return false;
        }

        game.Title = DosPath.ToTitle(game.Title);
        game.Year ??= release.Year;
        game.Publisher ??= release.Publisher;
        return true;
    }

    /// <summary>After an installation finished, finds the installed game in the game folder.</summary>
    public static (ExecutableCandidate? Game, ExecutableCandidate? Setup, IReadOnlyList<ExecutableCandidate> All) FindInstalledGame(string gameFolder)
    {
        var all = ExecutableScanner.ScanFolder(gameFolder, 5);
        return (ExecutableScanner.BestGame(all), ExecutableScanner.BestSetup(all), all);
    }

    /// <summary>Extracts a game archive (ZIP or 7z) into <paramref name="destination"/>, flattening a single top-level folder.</summary>
    public static async Task<string> ExtractArchiveAsync(string zipPath, string destination, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destination);
        await Task.Run(
            () =>
            {
                var prefix = CommonTopFolder(GameArchive.List(zipPath).Select(e => e.Name));
                var destRoot = Path.GetFullPath(destination);
                GameArchive.Extract(
                    zipPath,
                    name =>
                    {
                        if (prefix is not null)
                        {
                            name = name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
                        }

                        if (string.IsNullOrEmpty(name))
                        {
                            return null;
                        }

                        var target = Path.GetFullPath(Path.Combine(destRoot, name));
                        var inside = target.StartsWith(destRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                        return inside ? target : null; // zip-slip protection
                    },
                    progress,
                    cancellationToken);
            },
            cancellationToken).ConfigureAwait(false);

        return destination;
    }

    internal static string? CommonTopFolder(IEnumerable<string> names)
    {
        string? top = null;
        foreach (var raw in names)
        {
            var n = raw.Replace('\\', '/');
            var slash = n.IndexOf('/');
            if (slash <= 0)
            {
                return null; // a file at the archive root
            }

            var first = n[..(slash + 1)];
            if (top is null)
            {
                top = first;
            }
            else if (!top.Equals(first, StringComparison.Ordinal))
            {
                return null;
            }
        }

        return top;
    }

    private static void FindImages(string folder, ImportAnalysis a)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Concat(Directory.EnumerateDirectories(folder).SelectMany(d => SafeFiles(d)))
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        var cues = files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cue" or ".ins").ToList();
        var cueData = cues.SelectMany(c => SafeCueFiles(c).Select(x => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(c)!, x))))
                          .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var f in files.OrderBy(f => f, NaturalStringComparer.Instance))
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is ".cue" or ".ins" or ".iso" or ".chd" || (ext == ".img" && DiscImageReader.IsCdImage(f) && !cueData.Contains(Path.GetFullPath(f))))
            {
                a.CdImages.Add(f);
            }
            else if (DiscImageReader.IsFloppyImage(f))
            {
                a.FloppyImages.Add(f);
            }
        }
    }

    private static long SafeLength(string file)
    {
        try
        {
            return new FileInfo(file).Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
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

    /// <summary>The data files (.bin) a cue sheet refers to, relative to the cue sheet.</summary>
    public static IEnumerable<string> SafeCueFiles(string cue)
    {
        try
        {
            return DiscImageReader.GetCueFiles(cue);
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>For a .bin/.gog data file, prefers the cue sheet next to it (needed for CD audio tracks).</summary>
    private static string PreferCueSheet(string image)
    {
        var ext = Path.GetExtension(image).ToLowerInvariant();
        if (ext is not (".bin" or ".gog" or ".img"))
        {
            return image;
        }

        var dir = Path.GetDirectoryName(image) ?? string.Empty;
        foreach (var cueExt in new[] { ".cue", ".ins" })
        {
            var cue = Path.Combine(dir, Path.GetFileNameWithoutExtension(image) + cueExt);
            if (File.Exists(cue))
            {
                return cue;
            }
        }

        return image;
    }

    public static string? FindCover(string folder)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return null;
        }

        try
        {
            var images = Directory.EnumerateFiles(folder)
                .Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .ToList();
            return images.FirstOrDefault(f => CoverNames.Any(n => Path.GetFileNameWithoutExtension(f).StartsWith(n, StringComparison.OrdinalIgnoreCase)))
                   ?? (images.Count == 1 ? images[0] : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool HasInstallArchives(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Take(5000)
                .Any(f => InstallArchiveExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool LooksLikeFloppySet(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        if (name.Contains("disk", StringComparison.OrdinalIgnoreCase) || name.Contains("floppy", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            return Directory.EnumerateDirectories(folder)
                .Any(d => Path.GetFileName(d).StartsWith("disk", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>"Game (Disk 1)" / "GAME1" / "game_disk2" / "Game 2 (Disk 1)" → "Game" / "GAME" / "game" / "Game 2".</summary>
    internal static string StripDiskSuffix(string name)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(name, @"[\s_\-]*[\(\[]?\s*(disk|disc|floppy)\s*\d+(\s*of\s*\d+)?\s*[\)\]]?$", string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // A bare number counts as the disk only without a "Disk N" marker: "Lemmings 2 (Disk 1)" is "Lemmings 2".
        if (s == name)
        {
            s = System.Text.RegularExpressions.Regex.Replace(s, @"[\s_\-]*\d$", string.Empty);
        }

        return string.IsNullOrWhiteSpace(s) ? name : s.Trim();
    }
}

/// <summary>Sorts "Disk 2" before "Disk 10".</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var si = i;
                var sj = j;
                while (i < x.Length && char.IsDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsDigit(y[j]))
                {
                    j++;
                }

                var nx = x[si..i].TrimStart('0');
                var ny = y[sj..j].TrimStart('0');
                var cmp = nx.Length != ny.Length ? nx.Length.CompareTo(ny.Length) : string.CompareOrdinal(nx, ny);
                if (cmp != 0)
                {
                    return cmp;
                }
            }
            else
            {
                var cmp = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (cmp != 0)
                {
                    return cmp;
                }

                i++;
                j++;
            }
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }
}
