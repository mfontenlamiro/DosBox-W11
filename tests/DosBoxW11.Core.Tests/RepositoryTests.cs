using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Tests;

/// <summary>The Repository tab: a folder of games read without adding them to the library.</summary>
public class RepositoryTests
{
    [Fact]
    public void ReadsEachGameOfTheFolderWithoutChangingAnything()
    {
        using var tmp = new TempDir();
        tmp.File("Repo/Captive (1990)(Mindscape Inc)/CAPTIVE.EXE", 100);
        tmp.File("Repo/Lemmings Installer/INSTALL.EXE", 100);
        tmp.File("Repo/Lemmings Installer/DISK1.LZH", 100);
        tmp.File("Repo/Notes/README.TXT", 10);
        var root = Path.Combine(tmp.Path, "Repo");
        var before = Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).Length;

        var items = CollectionScanner.FindGames(root).Select(e => Repository.Analyze(e, null)).ToDictionary(i => Path.GetFileName(i.Path));

        var captive = items["Captive (1990)(Mindscape Inc)"];
        Assert.Equal(("Captive", 1990, "Mindscape Inc", ImportOutcome.Ready), (captive.Title, captive.Year, captive.Publisher, captive.Outcome));
        Assert.Equal(ImportOutcome.NeedsInstall, items["Lemmings Installer"].Outcome);
        Assert.False(items.ContainsKey("Notes"));
        Assert.Equal(before, Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void NoticesWhenAGameChanged()
    {
        using var tmp = new TempDir();
        var exe = tmp.File("Repo/Doom/DOOM.EXE", 100);
        var item = Repository.Analyze(new CollectionEntry(Path.GetDirectoryName(exe)!, SourceKind.Folder), null);
        Assert.True(Repository.IsCurrent(item));

        tmp.File("Repo/Doom/DOOM2.EXE", 300);
        Assert.False(Repository.IsCurrent(item));
    }

    [Fact]
    public void IdsStayTheSameForTheSamePath()
    {
        Assert.Equal(Repository.IdFor(@"C:\Games\Doom"), Repository.IdFor(@"C:\Games\Doom\"));
        Assert.NotEqual(Repository.IdFor(@"C:\Games\Doom"), Repository.IdFor(@"C:\Games\Doom 2"));
        Assert.Equal(16, Repository.IdFor(@"C:\Games\Doom").Length);
    }

    [Fact]
    public void DamagedArchivesAreListedWithTheReason()
    {
        using var tmp = new TempDir();
        var path = Path.Combine(tmp.Path, "Broken.7z");
        File.WriteAllBytes(path, new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4, 1, 2, 3 });

        var item = Repository.Analyze(new CollectionEntry(path, SourceKind.Archive), null);
        Assert.Equal(ImportOutcome.NoProgram, item.Outcome);
        Assert.Contains("can't be opened", item.Note);
    }

    [Fact]
    public void RemembersWhatWasFound()
    {
        using var tmp = new TempDir();
        var store = new LibraryStore(new AppPaths(tmp.Path));
        store.SaveRepository(new RepositoryData
        {
            Folder = @"D:\Games",
            Items = { new RepositoryItem { Id = "1", Path = @"D:\Games\Doom", Title = "Doom", Outcome = ImportOutcome.Ready, Year = 1993 } },
        });

        var data = store.LoadRepository();
        Assert.Equal(@"D:\Games", data.Folder);
        var item = Assert.Single(data.Items);
        Assert.Equal(("Doom", 1993, ImportOutcome.Ready), (item.Title, item.Year, item.Outcome));
    }

    [Fact]
    public void MovesRepositoryDataFromEarlierVersionsNextToTheLauncher()
    {
        using var tmp = new TempDir();
        var data = Path.Combine(tmp.Path, "data");
        var oldArt = Path.Combine(data, "repository-art", "abc-cover.png");
        Directory.CreateDirectory(Path.GetDirectoryName(oldArt)!);
        File.WriteAllText(oldArt, "png");
        new LibraryStore(new AppPaths(data, data)).SaveRepository(new RepositoryData
        {
            Folder = @"D:\Games",
            Items = { new RepositoryItem { Id = "abc", Path = @"D:\Games\Doom", Title = "Doom", CoverImage = oldArt } },
        });
        Assert.True(File.Exists(Path.Combine(data, "repository.json")));

        var paths = new AppPaths(data, Path.Combine(tmp.Path, "app", "Repository"));
        var item = Assert.Single(new LibraryStore(paths).LoadRepository().Items);

        Assert.Equal(Path.Combine(paths.RepositoryArtDir, "abc-cover.png"), item.CoverImage);
        Assert.True(File.Exists(item.CoverImage));
        Assert.True(File.Exists(paths.RepositoryFile));
        Assert.False(File.Exists(Path.Combine(data, "repository.json")));
    }
}
