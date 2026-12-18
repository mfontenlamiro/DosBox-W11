using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Metadata;

/// <summary>Collects the files and names of a game and identifies it with the <see cref="DosGameDatabase"/>.</summary>
public static class GameIdentifier
{
    /// <summary>Identifies a game that is being added.</summary>
    public static IdentifyResult Identify(DosGameDatabase db, ImportAnalysis a)
    {
        var files = new List<HostFile>();
        switch (a.Kind)
        {
            case SourceKind.Folder:
                files.AddRange(DosGameDatabase.CollectFiles(a.SourcePath));
                break;
            case SourceKind.CdImage:
                files.AddRange(ImageFiles(a.CdImages, cd: true));
                break;
            case SourceKind.FloppyImage:
                files.AddRange(ImageFiles(a.FloppyImages, cd: false));
                break;
            case SourceKind.Archive:
                files.AddRange(a.ArchiveFiles);
                break;
        }

        var hints = new List<string?>
        {
            a.ImportedConfig?.Title,
            SourceName(a.SourcePath, a.Kind),
            a.SuggestedTitle,
            ProgramName(a.SuggestedGame?.RelativePath),
        };
        return db.Identify(files, WithoutDates(hints), year: YearOf(hints));
    }

    /// <summary>Identifies a game already in the library.</summary>
    public static IdentifyResult Identify(DosGameDatabase db, Game game)
    {
        var files = new List<HostFile>();
        if (!string.IsNullOrEmpty(game.GameFolder))
        {
            files.AddRange(DosGameDatabase.CollectFiles(game.GameFolder));
        }

        files.AddRange(ImageFiles(game.CdImages, cd: true));
        files.AddRange(ImageFiles(game.FloppyImages, cd: false));
        files.AddRange(ImageFiles(game.InstallImages.Where(DiscImageReader.IsCdImage), cd: true));
        files.AddRange(ImageFiles(game.InstallImages.Where(DiscImageReader.IsFloppyImage), cd: false));
        if (!string.IsNullOrEmpty(game.InstallSourceFolder))
        {
            files.AddRange(DosGameDatabase.CollectFiles(game.InstallSourceFolder));
        }

        var hints = new List<string?>
        {
            game.Title,
            string.IsNullOrEmpty(game.GameFolder) ? null : Path.GetFileName(game.GameFolder.TrimEnd('\\', '/')),
            ProgramName(game.Executable),
        };
        return db.Identify(files, WithoutDates(hints), year: YearOf(hints) ?? game.Year);
    }

    /// <summary>Copies the database information into the game.</summary>
    public static void Apply(Game game, GameMatch match, bool replaceTitle = true)
    {
        game.DatabaseName = match.Name;
        if (replaceTitle)
        {
            game.Title = match.Title;
        }

        game.Year = match.Year ?? game.Year;
        game.Genre = match.Genre ?? game.Genre;
        game.Developer ??= match.Developer;
    }

    private static IEnumerable<HostFile> ImageFiles(IEnumerable<string> images, bool cd)
    {
        foreach (var image in images.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(image))
            {
                continue;
            }

            if (!cd)
            {
                // Floppy images are themselves in the database.
                yield return new HostFile(Path.GetFileName(image), new FileInfo(image).Length, image);
            }

            IReadOnlyList<MediaFile> inner;
            try
            {
                inner = cd ? DiscImageReader.ListFiles(image) : DiscImageReader.ListFloppyFiles(image);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var f in inner)
            {
                yield return new HostFile(f.RelativePath, f.Size, null);
            }
        }
    }

    /// <summary>The release year written in one of the names ("Captive (1990)(Mindscape)" → 1990).</summary>
    private static int? YearOf(List<string?> hints) =>
        hints.Select(h => h is null ? null : Util.DosPath.ParseReleaseName(h).Year).FirstOrDefault(y => y is not null);

    /// <summary>Adds each name without a trailing release date ("Doom (December 10, 1993)" → "Doom").</summary>
    private static List<string?> WithoutDates(List<string?> hints)
    {
        var result = new List<string?>(hints);
        foreach (var h in hints)
        {
            if (h is not null && Util.DosPath.ParseReleaseName(h) is { HasDate: true } split)
            {
                result.Add(split.Title);
            }
        }

        return result;
    }

    private static string SourceName(string path, SourceKind kind) =>
        kind == SourceKind.Folder
            ? Path.GetFileName(path.TrimEnd('\\', '/'))
            : GameImporter.StripDiskSuffix(Path.GetFileNameWithoutExtension(path));

    private static string? ProgramName(string? relativePath) =>
        string.IsNullOrEmpty(relativePath) || relativePath.Contains(':') ? null : Path.GetFileNameWithoutExtension(relativePath.Replace('\\', '/'));
}
