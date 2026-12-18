using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Tests;

/// <summary>Games packed as 7-Zip archives. The archives hold PRINCE\PRINCE.EXE, PRINCE\DATA\LEVEL1.DAT and an empty PRINCE\SAVES folder.</summary>
public class ArchiveTests
{
    // Made with: 7z a -mx=9 (solid LZMA2)
    private const string Lzma2 = "N3q8ryccAASKEm1fCAEAAAAAAAAiAAAAAAAAAFNJ8S0BAG9sZXZlbCBvbmUKTVoAAQIDBAUGBwgJCgsMDQ4PEBESExQVFhcYGRobHB0eHyAhIiMkJSYnKCkqKywtLi8wMTIzNDU2Nzg5Ojs8PT4/QEFCQ0RFRkdISUpLTE1OT1BRUlNUVVZXWFlaW1xdXl9gYWJjAAAAgTMHrg/UkfZdQhX2s0V9aU2L+82eS/izO+RCpoigeEmyTPh1AD1QVWCwU2QbfZ+EkqbykEOJfmIXlr3aYIuWIhDb8iF2LroHxtGOPLykLR2idAxXlzKw2RTFj8JSuYde1mXO6RrF0LagnmJByliXsZTryh2U3HDfaumoRcV+MlOoowAxNj+bUuy4omiBJfAAAAAXBnQBCYCUAAcLAQABIwMBAQVdABAAAAyBCgoBVWI7agAA";

    // Made with: 7z a -m0=BCJ2 -m1=LZMA -m2=LZMA -m3=LZMA (the x86 filter used for programs)
    private const string Bcj2 = "N3q8ryccAASx4jKRLAEAAAAAAAAiAAAAAAAAAN/8ZH4ANhlLMukg9psZVH7v7Ai8IszVd5e3omasoh+/1ClsJEjzzXE4w51IYpmqK5D1x+H1QeIdGncZt62VZ3WLTVf1T1S3ixASht50NX70A5TiNkST0U1lOu98SFaJGD07MQjJrU3i+a5I7llpR6C/cAAAAAAAAAAAAAAAAAAAAAAAgTMHrm3EjwdWY6ezJOzVBDjVWqrKKovf40sQYoAD/fvSayxAuc/vEaHup7fGRO9Rnxvpztq1OA027JW40ySDeZhtIQZuBBjBq8XyXOv4yXXsbi3tqAgOOEAHYO74vvm/E9+Go4/17wbalHNlUHv+OC0nF37wbbNM0IpbGfQx1gqtOFEJx3Gf9xkqHgAsqTtMYTsliM0yofQ1JdsiJxCfnWvXqY8e7C4AVrf6AAAXBn0BCYCvAAcLAQABIwMBAQVdABAAAAyBSgoB84hIPQAA";

    // Made with: 7z a -psecret -mhe=on (password, encrypted file list)
    private const string Password = "N3q8ryccAAQeYQTSQAEAAAAAAAA/AAAAAAAAAHAqmHKSxv9aMAhGCN2aVTkYDLfryq0bpt1RtK/pD+Z0y8PUzYVrnXBxuT59YEH8emHVF9FmlQPX92tobodTgUdvIbCyhNT5IdbP88gWReXwq4RpLmMZIwTp8Dq9euYvFxs7AWqKt9Y7SzkrKxOlvM6CeU0kxDfm6tU0Mt/t1HXykDSCcLITPkeeJGX3efYsDSsl3BHZxkAlIK2yxZL5X8qiScBM6eYf8eQ+HM0UkqccnqPr+7JGSsUSP5kwjrusZg38mdfoX+uUGvnWytLv3oriKTJoC2hHGuNh/EleHqjQItVL85Kizl1f2tBmq0LDZ1sBseX3wBMHfdFSN+P8BKdwVOhAyQaEgSILmxc/8DFa5BU0U4Coeq3C3qvq0meFEzfwRGHgBZUBrp+yzSDCEJid2Zepup49rlkaT7gqifOGmY3aEhcGgIABCYDAAAcLAQACJAbxBwESUw9ln1Uwuo2uOaOebcNNV1y4IwMBAQVdABAAAAEADICygSoKARjFkEAAAA==";

    private static string Write(TempDir tmp, string name, string base64)
    {
        var path = Path.Combine(tmp.Path, name);
        File.WriteAllBytes(path, Convert.FromBase64String(base64));
        return path;
    }

    [Theory]
    [InlineData(Lzma2)]
    [InlineData(Bcj2)]
    public async Task ExtractsSevenZipFlatteningSingleTopFolder(string archive)
    {
        using var tmp = new TempDir();
        var path = Write(tmp, "prince.7z", archive);
        Assert.Equal(SourceKind.Archive, GameImporter.Classify(path));

        var dest = Path.Combine(tmp.Path, "out");
        await GameImporter.ExtractArchiveAsync(path, dest);
        var exe = File.ReadAllBytes(Path.Combine(dest, "PRINCE.EXE"));
        Assert.Equal(new byte[] { (byte)'M', (byte)'Z' }.Concat(Enumerable.Range(0, 100).Select(i => (byte)i)), exe);
        Assert.Equal("level one\n", File.ReadAllText(Path.Combine(dest, "DATA", "LEVEL1.DAT")));
        Assert.True(Directory.Exists(Path.Combine(dest, "SAVES")));
    }

    [Fact]
    public void PreviewsASevenZipArchiveWithoutExtractingIt()
    {
        using var tmp = new TempDir();
        var path = Write(tmp, "Prince of Persia.7z", Lzma2);

        var a = GameImporter.AnalyzeArchive(path);
        Assert.Equal("PRINCE.EXE", a.SuggestedGame?.RelativePath);
        var file = Assert.Single(a.ArchiveFiles);
        Assert.Equal(("PRINCE.EXE", 102L, (uint?)0x4d3f8168), (file.RelativePath, file.Size, file.Crc));
        Assert.Empty(Directory.GetDirectories(tmp.Path)); // nothing was extracted
    }

    [Fact]
    public void FindsSevenZipArchivesInAFolderOfGames()
    {
        using var tmp = new TempDir();
        tmp.File("PC Games/Doom/DOOM.EXE", 100);
        Write(tmp, Path.Combine("PC Games", "Prince.7z"), Lzma2);

        var root = Path.Combine(tmp.Path, "PC Games");
        Assert.True(CollectionScanner.IsCollection(root));
        var found = CollectionScanner.FindGames(root).Select(e => (e.Name, e.Kind)).ToList();
        Assert.Contains(("Prince.7z", SourceKind.Archive), found);
        Assert.Contains(("Doom", SourceKind.Folder), found);
    }

    [Fact]
    public async Task PasswordProtectedArchivesGiveAClearMessage()
    {
        using var tmp = new TempDir();
        var path = Write(tmp, "secret.7z", Password);

        var ex = Assert.Throws<GameArchiveException>(() => GameImporter.AnalyzeArchive(path));
        Assert.Contains("password", ex.Message);
        await Assert.ThrowsAsync<GameArchiveException>(() => GameImporter.ExtractArchiveAsync(path, Path.Combine(tmp.Path, "out")));
    }

    [Fact]
    public void DamagedArchivesGiveAClearMessage()
    {
        using var tmp = new TempDir();
        var bytes = Convert.FromBase64String(Lzma2)[..60];
        var path = Path.Combine(tmp.Path, "broken.7z");
        File.WriteAllBytes(path, bytes);

        var ex = Assert.Throws<GameArchiveException>(() => GameArchive.List(path));
        Assert.Contains("can't be opened", ex.Message);
    }
}
