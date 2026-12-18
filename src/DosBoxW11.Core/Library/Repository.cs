using System.Security.Cryptography;
using System.Text;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Library;

/// <summary>Reads a folder of games into <see cref="RepositoryItem"/>s, reusing what is already known.</summary>
public static class Repository
{
    /// <summary>A short id for a path that stays the same between runs.</summary>
    public static string IdFor(string path)
    {
        var key = System.IO.Path.GetFullPath(path).TrimEnd('\\', '/').ToUpperInvariant();
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
    }

    /// <summary>Size and date of a file, or of a folder's own entry.</summary>
    public static (long Size, DateTime ModifiedUtc) Signature(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var f = new FileInfo(path);
                return (f.Length, f.LastWriteTimeUtc);
            }

            if (Directory.Exists(path))
            {
                var d = new DirectoryInfo(path);
                var size = 0L;
                foreach (var f in d.EnumerateFiles())
                {
                    size += f.Length;
                }

                return (size, d.LastWriteTimeUtc);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return (0, DateTime.MinValue);
    }

    /// <summary>True when the item still describes the file or folder as it is now.</summary>
    public static bool IsCurrent(RepositoryItem item)
    {
        var (size, modified) = Signature(item.Path);
        return item.Size == size && item.ModifiedUtc == modified;
    }

    /// <summary>Analyses one game of the folder and recognises it with the database (if given).</summary>
    public static RepositoryItem Analyze(CollectionEntry entry, DosGameDatabase? db)
    {
        var (size, modified) = Signature(entry.Path);
        var name = entry.Kind == SourceKind.Folder
            ? System.IO.Path.GetFileName(entry.Path.TrimEnd('\\', '/'))
            : GameImporter.StripDiskSuffix(System.IO.Path.GetFileNameWithoutExtension(entry.Path));
        var release = DosPath.ParseReleaseName(name);
        if (!release.HasDate && entry.Kind != SourceKind.Folder)
        {
            release = DosPath.ParseReleaseName(System.IO.Path.GetFileName(entry.Path));
        }

        var item = new RepositoryItem
        {
            Id = IdFor(entry.Path),
            Path = entry.Path,
            Kind = entry.Kind,
            Size = size,
            ModifiedUtc = modified,
            Title = DosPath.ToTitle(name),
            Year = release.Year,
            Publisher = release.Publisher,
        };

        try
        {
            var analysis = entry.Kind == SourceKind.Archive ? GameImporter.AnalyzeArchive(entry.Path) : GameImporter.Analyze(entry.Path);
            item.Title = string.IsNullOrWhiteSpace(analysis.SuggestedTitle) ? item.Title : analysis.SuggestedTitle;
            var identity = db is null ? IdentifyResult.None : GameIdentifier.Identify(db, analysis);
            item.Outcome = CollectionScanner.Predict(analysis, identity);
            if (identity.Confident is { } match)
            {
                item.DatabaseName = match.Name;
                item.Title = match.Title;
                item.Year = match.Year ?? item.Year;
                item.Genre = match.Genre;
                item.Developer = match.Developer;
            }
        }
        catch (Exception ex)
        {
            // A damaged archive or image is still listed, with the reason.
            item.Outcome = ImportOutcome.NoProgram;
            item.Note = ex.Message;
        }

        return item;
    }
}
