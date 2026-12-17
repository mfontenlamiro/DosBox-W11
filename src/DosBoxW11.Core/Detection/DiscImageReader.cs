using System.Text;

namespace DosBoxW11.Core.Detection;

/// <summary>
/// Reads the file list of an ISO 9660 CD image (ISO, BIN/CUE, GOG .ins/.gog, raw .img) without
/// mounting it, so the launcher can find the installer on a disc image automatically.
/// </summary>
public static class DiscImageReader
{
    private static readonly (int SectorSize, int Offset)[] Layouts =
    {
        (2048, 0),  // plain ISO
        (2352, 16), // raw MODE1/2352
        (2352, 24), // raw MODE2/2352 (form 1)
        (2336, 8),  // MODE2/2336
    };

    public static readonly string[] CdImageExtensions = { ".iso", ".cue", ".ins", ".bin", ".gog", ".img", ".mdf", ".chd" };

    public static readonly string[] FloppyImageExtensions = { ".ima", ".img", ".vfd", ".flp", ".dsk", ".144" };

    /// <summary>Largest size considered a floppy image (2.88 MB disk plus slack).</summary>
    public const long MaxFloppyImageSize = 3_000_000;

    /// <summary>True if the file looks like a CD image (by extension and, for .img, by size).</summary>
    public static bool IsCdImage(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".img")
        {
            try
            {
                return new FileInfo(path).Length > MaxFloppyImageSize;
            }
            catch (IOException)
            {
                return false;
            }
        }

        return ext is ".iso" or ".cue" or ".ins" or ".chd" or ".mdf";
    }

    /// <summary>True if the file looks like a floppy disk image.</summary>
    public static bool IsFloppyImage(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!FloppyImageExtensions.Contains(ext))
        {
            return false;
        }

        try
        {
            return new FileInfo(path).Length <= MaxFloppyImageSize;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Lists files on the image (up to <paramref name="maxDepth"/> directory levels).
    /// Returns an empty list if the image cannot be read (unsupported or not ISO 9660).
    /// </summary>
    public static IReadOnlyList<MediaFile> ListFiles(string imagePath, int maxDepth = 2)
    {
        try
        {
            var dataFile = ResolveDataFile(imagePath);
            if (dataFile is null || !File.Exists(dataFile))
            {
                return Array.Empty<MediaFile>();
            }

            using var stream = new FileStream(dataFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            return ListFiles(stream, maxDepth);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Array.Empty<MediaFile>();
        }
    }

    /// <summary>Lists files from a stream containing an ISO 9660 image in any supported sector layout.</summary>
    public static IReadOnlyList<MediaFile> ListFiles(Stream stream, int maxDepth = 2)
    {
        foreach (var layout in Layouts)
        {
            var pvd = ReadSector(stream, layout, 16);
            if (pvd is null || pvd[0] != 1 || Encoding.ASCII.GetString(pvd, 1, 5) != "CD001")
            {
                continue;
            }

            var rootLba = BitConverter.ToUInt32(pvd, 156 + 2);
            var rootSize = BitConverter.ToUInt32(pvd, 156 + 10);
            var files = new List<MediaFile>();
            Walk(stream, layout, rootLba, rootSize, string.Empty, 0, maxDepth, files, new HashSet<uint>());
            return files;
        }

        return Array.Empty<MediaFile>();
    }

    private static void Walk(Stream stream, (int SectorSize, int Offset) layout, uint lba, uint size, string prefix,
        int depth, int maxDepth, List<MediaFile> files, HashSet<uint> visited)
    {
        if (!visited.Add(lba) || size > 4 * 1024 * 1024)
        {
            return;
        }

        var sectors = (int)((size + 2047) / 2048);
        for (var s = 0; s < sectors; s++)
        {
            var data = ReadSector(stream, layout, lba + (uint)s);
            if (data is null)
            {
                return;
            }

            var pos = 0;
            while (pos < 2048)
            {
                var len = data[pos];
                if (len == 0)
                {
                    break; // rest of the sector is padding
                }

                if (pos + len > 2048 || len < 34)
                {
                    break;
                }

                var extent = BitConverter.ToUInt32(data, pos + 2);
                var dataLen = BitConverter.ToUInt32(data, pos + 10);
                var flags = data[pos + 25];
                var nameLen = data[pos + 32];
                if (nameLen > 0 && pos + 33 + nameLen <= 2048)
                {
                    var isSpecial = nameLen == 1 && (data[pos + 33] == 0 || data[pos + 33] == 1);
                    if (!isSpecial)
                    {
                        var name = Encoding.ASCII.GetString(data, pos + 33, nameLen);
                        var semi = name.IndexOf(';');
                        if (semi >= 0)
                        {
                            name = name[..semi];
                        }

                        name = name.TrimEnd('.');
                        var rel = prefix.Length == 0 ? name : prefix + "\\" + name;
                        if ((flags & 0x02) != 0)
                        {
                            if (depth < maxDepth)
                            {
                                Walk(stream, layout, extent, dataLen, rel, depth + 1, maxDepth, files, visited);
                            }
                        }
                        else
                        {
                            files.Add(new MediaFile(rel, dataLen));
                        }
                    }
                }

                pos += len;
            }
        }
    }

    private static byte[]? ReadSector(Stream stream, (int SectorSize, int Offset) layout, uint lba)
    {
        var position = (long)lba * layout.SectorSize + layout.Offset;
        if (position + 2048 > stream.Length)
        {
            return null;
        }

        stream.Position = position;
        var buffer = new byte[2048];
        var read = 0;
        while (read < 2048)
        {
            var n = stream.Read(buffer, read, 2048 - read);
            if (n == 0)
            {
                return null;
            }

            read += n;
        }

        return buffer;
    }

    /// <summary>Lists the root directory of a FAT12 floppy image. Returns an empty list if it cannot be read.</summary>
    public static IReadOnlyList<MediaFile> ListFloppyFiles(string imagePath)
    {
        try
        {
            var data = File.ReadAllBytes(imagePath);
            return ListFloppyFiles(data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<MediaFile>();
        }
    }

    public static IReadOnlyList<MediaFile> ListFloppyFiles(byte[] data)
    {
        if (data.Length < 512)
        {
            return Array.Empty<MediaFile>();
        }

        int bytesPerSector = BitConverter.ToUInt16(data, 11);
        int reserved = BitConverter.ToUInt16(data, 14);
        int fats = data[16];
        int rootEntries = BitConverter.ToUInt16(data, 17);
        int sectorsPerFat = BitConverter.ToUInt16(data, 22);
        if (bytesPerSector is not (512 or 1024 or 2048) || fats is < 1 or > 2 || rootEntries is 0 or > 1024 || sectorsPerFat == 0)
        {
            return Array.Empty<MediaFile>();
        }

        var rootOffset = (reserved + fats * sectorsPerFat) * bytesPerSector;
        var files = new List<MediaFile>();
        for (var i = 0; i < rootEntries; i++)
        {
            var e = rootOffset + i * 32;
            if (e + 32 > data.Length)
            {
                break;
            }

            var first = data[e];
            if (first == 0)
            {
                break; // end of directory
            }

            var attr = data[e + 11];
            if (first == 0xE5 || (attr & 0x08) != 0 || (attr & 0x10) != 0 || attr == 0x0F)
            {
                continue; // deleted, volume label, sub-directory or LFN entry
            }

            var name = Encoding.ASCII.GetString(data, e, 8).TrimEnd();
            var ext = Encoding.ASCII.GetString(data, e + 8, 3).TrimEnd();
            var size = BitConverter.ToUInt32(data, e + 28);
            files.Add(new MediaFile(ext.Length > 0 ? name + "." + ext : name, size));
        }

        return files;
    }

    /// <summary>For cue sheets returns the first data track file; for other images returns the path itself.</summary>
    public static string? ResolveDataFile(string imagePath)
    {
        var ext = Path.GetExtension(imagePath).ToLowerInvariant();
        if (ext is not (".cue" or ".ins"))
        {
            return imagePath;
        }

        var dir = Path.GetDirectoryName(imagePath) ?? string.Empty;
        foreach (var file in GetCueFiles(imagePath))
        {
            var full = Path.IsPathRooted(file) ? file : Path.Combine(dir, file);
            if (File.Exists(full))
            {
                return full;
            }
        }

        return null;
    }

    /// <summary>Files referenced by a cue sheet (FILE "name" BINARY lines).</summary>
    public static IReadOnlyList<string> GetCueFiles(string cuePath)
    {
        var result = new List<string>();
        foreach (var raw in File.ReadLines(cuePath))
        {
            var line = raw.Trim();
            if (!line.StartsWith("FILE", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var firstQuote = line.IndexOf('"');
            var lastQuote = line.LastIndexOf('"');
            if (firstQuote >= 0 && lastQuote > firstQuote)
            {
                result.Add(line[(firstQuote + 1)..lastQuote]);
            }
            else
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    result.Add(parts[1]);
                }
            }
        }

        return result;
    }
}
