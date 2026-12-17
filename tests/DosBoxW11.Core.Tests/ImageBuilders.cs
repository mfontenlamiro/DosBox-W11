using System.Text;

namespace DosBoxW11.Core.Tests;

/// <summary>Builds tiny ISO 9660 and FAT12 images in memory for tests.</summary>
public static class ImageBuilders
{
    /// <summary>Creates an ISO with the given root files and one sub-directory, using the requested raw sector layout.</summary>
    public static byte[] BuildIso(IReadOnlyList<(string Name, int Size)> rootFiles, string? subDir = null,
        IReadOnlyList<(string Name, int Size)>? subFiles = null, int sectorSize = 2048, int offset = 0)
    {
        // Logical layout (2048-byte sectors): 16 PVD, 17 terminator, 18 root dir, 19 sub dir, 20+ file data.
        var logical = new List<byte[]>();
        for (var i = 0; i < 16; i++)
        {
            logical.Add(new byte[2048]);
        }

        const int rootLba = 18;
        const int subLba = 19;
        var nextData = 20;

        var pvd = new byte[2048];
        pvd[0] = 1;
        Encoding.ASCII.GetBytes("CD001").CopyTo(pvd, 1);
        pvd[6] = 1;
        WriteRecord(pvd, 156, rootLba, 2048, isDir: true, name: new byte[] { 0 });
        logical.Add(pvd);

        var term = new byte[2048];
        term[0] = 255;
        Encoding.ASCII.GetBytes("CD001").CopyTo(term, 1);
        logical.Add(term);

        var root = new byte[2048];
        var pos = 0;
        pos += WriteRecord(root, pos, rootLba, 2048, true, new byte[] { 0 });
        pos += WriteRecord(root, pos, rootLba, 2048, true, new byte[] { 1 });
        foreach (var (name, size) in rootFiles)
        {
            pos += WriteRecord(root, pos, nextData++, size, false, Encoding.ASCII.GetBytes(name + ";1"));
        }

        if (subDir is not null)
        {
            pos += WriteRecord(root, pos, subLba, 2048, true, Encoding.ASCII.GetBytes(subDir));
        }

        logical.Add(root);

        var sub = new byte[2048];
        if (subDir is not null)
        {
            var p = 0;
            p += WriteRecord(sub, p, subLba, 2048, true, new byte[] { 0 });
            p += WriteRecord(sub, p, rootLba, 2048, true, new byte[] { 1 });
            foreach (var (name, size) in subFiles ?? Array.Empty<(string, int)>())
            {
                p += WriteRecord(sub, p, nextData++, size, false, Encoding.ASCII.GetBytes(name + ";1"));
            }
        }

        logical.Add(sub);
        while (logical.Count < nextData + 1)
        {
            logical.Add(new byte[2048]);
        }

        var output = new MemoryStream();
        foreach (var sector in logical)
        {
            var raw = new byte[sectorSize];
            Array.Copy(sector, 0, raw, offset, 2048);
            output.Write(raw);
        }

        return output.ToArray();
    }

    private static int WriteRecord(byte[] buffer, int pos, int lba, int size, bool isDir, byte[] name)
    {
        var len = 33 + name.Length;
        if (len % 2 == 1)
        {
            len++;
        }

        buffer[pos] = (byte)len;
        BitConverter.GetBytes((uint)lba).CopyTo(buffer, pos + 2);
        BitConverter.GetBytes((uint)size).CopyTo(buffer, pos + 10);
        buffer[pos + 25] = (byte)(isDir ? 2 : 0);
        buffer[pos + 32] = (byte)name.Length;
        name.CopyTo(buffer, pos + 33);
        return len;
    }

    /// <summary>Creates a 1.44 MB FAT12 floppy image with the given root files.</summary>
    public static byte[] BuildFloppy(IReadOnlyList<(string Name, string Ext, int Size)> files)
    {
        var data = new byte[1_474_560];
        BitConverter.GetBytes((ushort)512).CopyTo(data, 11);
        data[13] = 1;
        BitConverter.GetBytes((ushort)1).CopyTo(data, 14);
        data[16] = 2;
        BitConverter.GetBytes((ushort)224).CopyTo(data, 17);
        BitConverter.GetBytes((ushort)2880).CopyTo(data, 19);
        BitConverter.GetBytes((ushort)9).CopyTo(data, 22);
        var root = (1 + 2 * 9) * 512;

        // Volume label first, which must be skipped.
        Encoding.ASCII.GetBytes("MYDISK     ").CopyTo(data, root);
        data[root + 11] = 0x08;
        var i = 1;
        foreach (var (name, ext, size) in files)
        {
            var e = root + i++ * 32;
            Encoding.ASCII.GetBytes(name.PadRight(8)).CopyTo(data, e);
            Encoding.ASCII.GetBytes(ext.PadRight(3)).CopyTo(data, e + 8);
            data[e + 11] = 0x20;
            BitConverter.GetBytes((uint)size).CopyTo(data, e + 28);
        }

        return data;
    }
}
