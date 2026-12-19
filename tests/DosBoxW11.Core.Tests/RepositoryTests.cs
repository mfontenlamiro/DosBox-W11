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

public class RepositoryFilesTests
{
    private static List<string> Names(IEnumerable<(string Path, bool IsFolder)> files) =>
        files.Select(f => Path.GetFileName(f.Path)).OrderBy(n => n, StringComparer.Ordinal).ToList();

    [Fact]
    public void ACdSheetComesWithItsDataFiles()
    {
        using var tmp = new TempDir();
        var cue = tmp.File(@"PC Games\Rebel Assault.cue", text: "FILE \"Rebel Assault (Track 1).bin\" BINARY\n  TRACK 01 MODE1/2352\n");
        tmp.File(@"PC Games\Rebel Assault (Track 1).bin", 100);
        tmp.File(@"PC Games\Rebel Assault.sub", 10);
        tmp.File(@"PC Games\Other Game.bin", 100);
        var files = Repository.FilesOf(new RepositoryItem { Path = cue, Kind = SourceKind.CdImage });
        Assert.Equal(new[] { "Rebel Assault (Track 1).bin", "Rebel Assault.cue", "Rebel Assault.sub" }, Names(files));
    }

    [Fact]
    public void AFloppySetComesWithAllItsDisks()
    {
        using var tmp = new TempDir();
        var first = tmp.File(@"PC Games\Lemmings (Disk 1 of 2).img", 1000);
        tmp.File(@"PC Games\Lemmings (Disk 2 of 2).img", 1000);
        tmp.File(@"PC Games\Lemmings 2 (Disk 1 of 3).img", 1000);
        var files = Repository.FilesOf(new RepositoryItem { Path = first, Kind = SourceKind.FloppyImage });
        Assert.Equal(new[] { "Lemmings (Disk 1 of 2).img", "Lemmings (Disk 2 of 2).img" }, Names(files));
    }

    [Fact]
    public void AFolderOrArchiveIsJustItself()
    {
        using var tmp = new TempDir();
        tmp.File(@"PC Games\Heretic\HERETIC.EXE", 10);
        var zip = tmp.File(@"PC Games\Doom.zip", 10);
        tmp.File(@"PC Games\Doom.txt", 10);
        var folder = Repository.FilesOf(new RepositoryItem { Path = Path.Combine(tmp.Path, "PC Games", "Heretic"), Kind = SourceKind.Folder });
        Assert.True(Assert.Single(folder).IsFolder);
        Assert.Equal(new[] { "Doom.zip" }, Names(Repository.FilesOf(new RepositoryItem { Path = zip, Kind = SourceKind.Archive })));
    }
}

public class LibraryMatchTests
{
    private static RepositoryItem Item(string path, string title, int? year = null, string? db = null) => new()
    {
        Path = path,
        Kind = SourceKind.Archive,
        Title = title,
        Year = year,
        DatabaseName = db,
        Outcome = ImportOutcome.NeedsInstall,
    };

    [Fact]
    public void FindsTheGameAddedFromThisArchiveEvenAfterItWasInstalled()
    {
        var game = new Game { Title = "Heretic", GameFolder = @"C:\Games\Heretic", SourcePath = @"Z:\PC Games\Heretic.zip" };
        var match = new LibraryIndex(new[] { game }).Find(Item(@"Z:\PC Games\Heretic.zip", "Heretic"));
        Assert.Equal(LibraryMatchKind.SameFiles, match.Kind);
        Assert.Same(game, match.Game);
    }

    [Fact]
    public void FindsTheSameGameAddedFromAnotherCopy()
    {
        var byDb = new Game { Title = "Theme Park", DatabaseName = "Theme Park (1994)(Bullfrog)", GameFolder = @"C:\Games\Theme" };
        var byTitle = new Game { Title = "The Lion King", Year = 1994, GameFolder = @"C:\Games\Lion" };
        var library = new LibraryIndex(new[] { byDb, byTitle });

        Assert.Same(byDb, library.Find(Item(@"Z:\Theme Park (Rev 1).zip", "Theme Park", 1994, "Theme Park (1994)(Bullfrog)")).Game);
        Assert.Same(byTitle, library.Find(Item(@"Z:\Lion King, The (1994)(Virgin).zip", "Lion King, The", 1994)).Game);
        Assert.Equal(LibraryMatchKind.SameGame, library.Find(Item(@"Z:\lionking.zip", "The Lion King")).Kind);
    }

    [Fact]
    public void DoesNotMixUpDifferentGames()
    {
        var library = new LibraryIndex(new[]
        {
            new Game { Title = "Lemmings", Year = 1991, GameFolder = @"C:\Games\Lemmings" },
            new Game { Title = "Doom", DatabaseName = "Doom (1993)(id Software)", GameFolder = @"C:\Games\Doom" },
        });

        Assert.Equal(LibraryMatchKind.None, library.Find(Item(@"Z:\Lemmings 2.zip", "Lemmings 2", 1993)).Kind);
        Assert.Equal(LibraryMatchKind.None, library.Find(Item(@"Z:\Lemmings (Demo).zip", "Lemmings (Demo)", 1991)).Kind);
        Assert.Equal(LibraryMatchKind.None, library.Find(Item(@"Z:\Lemmings 1995.zip", "Lemmings", 1995)).Kind);
        Assert.Equal(LibraryMatchKind.None, library.Find(Item(@"Z:\Doom II.zip", "Doom", 1994, "Doom II (1994)(id Software)")).Kind);
    }
}
