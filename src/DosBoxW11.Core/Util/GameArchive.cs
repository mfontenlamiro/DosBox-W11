using System.IO.Compression;
using SharpCompress.Archives.SevenZip;

namespace DosBoxW11.Core.Util;

/// <summary>One entry of a game archive. Names use '/' and folders end with '/'.</summary>
public sealed record ArchiveEntryInfo(string Name, long Size, uint? Crc)
{
    public bool IsFolder => Name.EndsWith('/');
}

/// <summary>Thrown when an archive can't be read, with a message that can be shown to the user.</summary>
public sealed class GameArchiveException : Exception
{
    public GameArchiveException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>Reads and extracts the archives games come in: ZIP and 7-Zip (.7z).</summary>
public static class GameArchive
{
    public static readonly string[] Extensions = { ".zip", ".7z" };

    /// <summary>True for a file whose extension is a supported game archive.</summary>
    public static bool IsGameArchive(string path) =>
        Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    private static bool IsSevenZip(string path) =>
        Path.GetExtension(path).Equals(".7z", StringComparison.OrdinalIgnoreCase);

    /// <summary>Lists the archive's entries without extracting anything.</summary>
    public static List<ArchiveEntryInfo> List(string path)
    {
        try
        {
            if (IsSevenZip(path))
            {
                using var archive = OpenSevenZip(path);
                return archive.Entries
                    .Select(e => new ArchiveEntryInfo(Normalize(e.Key, e.IsDirectory), e.Size, e.Crc == 0 ? null : (uint)e.Crc))
                    .Where(e => e.Name.Length > 0)
                    .ToList();
            }

            using var zip = ZipFile.OpenRead(path);
            return zip.Entries
                .Select(e => new ArchiveEntryInfo(Normalize(e.FullName, false), e.Length, e.Crc32))
                .Where(e => e.Name.Length > 0)
                .ToList();
        }
        catch (GameArchiveException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or SharpCompress.Common.ArchiveException or InvalidOperationException)
        {
            throw Unreadable(path, ex);
        }
    }

    /// <summary>
    /// Extracts every entry. <paramref name="targetFor"/> maps an entry name to the file or folder to
    /// write, or null to skip it.
    /// </summary>
    public static void Extract(string path, Func<string, string?> targetFor, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        try
        {
            if (IsSevenZip(path))
            {
                ExtractSevenZip(path, targetFor, progress, cancellationToken);
            }
            else
            {
                ExtractZip(path, targetFor, progress, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or SharpCompress.Common.ArchiveException or InvalidOperationException)
        {
            throw Unreadable(path, ex);
        }
    }

    private static void ExtractZip(string path, Func<string, string?> targetFor, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var zip = ZipFile.OpenRead(path);
        var entries = zip.Entries.ToList();
        for (var i = 0; i < entries.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[i];
            var name = Normalize(entry.FullName, false);
            var target = name.Length == 0 ? null : targetFor(name);
            if (target is not null)
            {
                if (name.EndsWith('/'))
                {
                    Directory.CreateDirectory(target);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                }
            }

            progress?.Report((i + 1) / (double)entries.Count);
        }
    }

    private static void ExtractSevenZip(string path, Func<string, string?> targetFor, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        using var archive = OpenSevenZip(path);
        var total = Math.Max(1, archive.Entries.Count());

        // 7-Zip archives are usually "solid": entries must be read in order, in one pass.
        using var reader = archive.ExtractAllEntries();
        var done = 0;
        while (reader.MoveToNextEntry())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = reader.Entry;
            var name = Normalize(entry.Key, entry.IsDirectory);
            var target = name.Length == 0 ? null : targetFor(name);
            if (target is not null)
            {
                if (entry.IsDirectory)
                {
                    Directory.CreateDirectory(target);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var output = File.Create(target);
                    reader.WriteEntryTo(output);
                    if (entry.LastModifiedTime is { } time)
                    {
                        output.Close();
                        TrySetTime(target, time);
                    }
                }
            }

            progress?.Report(++done / (double)total);
        }
    }

    private static SevenZipArchive OpenSevenZip(string path)
    {
        SevenZipArchive? archive = null;
        bool encrypted;
        try
        {
            archive = SevenZipArchive.Open(path, null);
            encrypted = archive.IsEncrypted || archive.Entries.Any(e => e.IsEncrypted);
        }
        catch (SharpCompress.Common.CryptographicException)
        {
            encrypted = true; // even the file list is encrypted
        }

        if (encrypted)
        {
            archive?.Dispose();
            throw new GameArchiveException(
                $"'{Path.GetFileName(path)}' is protected with a password. Extract it with 7-Zip first, then add the folder.");
        }

        return archive!;
    }

    private static string Normalize(string? name, bool isFolder)
    {
        var n = (name ?? string.Empty).Replace('\\', '/').TrimStart('/');
        if (isFolder && n.Length > 0 && !n.EndsWith('/'))
        {
            n += "/";
        }

        return n;
    }

    private static void TrySetTime(string file, DateTime time)
    {
        try
        {
            File.SetLastWriteTime(file, time);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
    }

    private static GameArchiveException Unreadable(string path, Exception ex) =>
        new($"'{Path.GetFileName(path)}' can't be opened: it may be damaged, incomplete or use an unsupported compression method. ({ex.Message})", ex);
}
