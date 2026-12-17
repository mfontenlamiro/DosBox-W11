using System.IO.Compression;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Tests;

public class CollectionTests
{
    /// <summary>A typical "PC Games" folder.</summary>
    private static TempDir BuildCollection()
    {
        var tmp = new TempDir();
        tmp.File(@"PC Games\Theme\MAIN.EXE", 2000);
        tmp.File(@"PC Games\Theme\SETUP.EXE", 500);
        tmp.File(@"PC Games\Theme\DATA\LEVELS.DAT", 100);
        tmp.File(@"PC Games\Doom\DOOM.EXE", 3000);
        // A game whose program is in a sub-folder.
        tmp.File(@"PC Games\Prince of Persia\POP\PRINCE.EXE", 1000);
        // A game with CD and INSTALL parts (still one game).
        tmp.File(@"PC Games\Rally\CD\RALLY.EXE", 1000);
        tmp.File(@"PC Games\Rally\INSTALL\INSTALL.EXE", 1000);
        // Category folder holding more games.
        tmp.File(@"PC Games\Adventures\Monkey Island\MONKEY.EXE", 1000);
        tmp.File(@"PC Games\Adventures\Loom\LOOM.EXE", 1000);
        // Loose archive, CD image (cue/bin) and a two-disk floppy set.
        var zip = Path.Combine(tmp.Path, "PC Games", "Keen.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(archive.CreateEntry("KEEN4E.EXE").Open());
            w.Write("x");
        }

        var bin = Path.Combine(tmp.Path, "PC Games", "Sierra.bin");
        File.WriteAllBytes(bin, ImageBuilders.BuildIso(new[] { ("INSTALL.EXE", 50_000), ("SIERRA.EXE", 300_000) }, sectorSize: 2352, offset: 16));
        File.WriteAllText(Path.Combine(tmp.Path, "PC Games", "Sierra.cue"), "FILE \"Sierra.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");
        var disk = ImageBuilders.BuildFloppy(new[] { ("INSTALL", "EXE", 30_000) });
        File.WriteAllBytes(Path.Combine(tmp.Path, "PC Games", "Lemmings Disk 1.img"), disk);
        File.WriteAllBytes(Path.Combine(tmp.Path, "PC Games", "Lemmings Disk 2.img"), disk);
        // Empty folder and a folder without programs.
        tmp.Dir(@"PC Games\Empty");
        tmp.File(@"PC Games\Manuals\README.TXT", 10);
        return tmp;
    }

    [Fact]
    public void FindsEveryGameInAFolderOfGames()
    {
        using var tmp = BuildCollection();
        var root = Path.Combine(tmp.Path, "PC Games");
        var found = CollectionScanner.FindGames(root).Select(e => (e.Name, e.Kind)).ToList();

        Assert.Equal(
            new[]
            {
                ("Keen.zip", SourceKind.Archive),
                ("Lemmings Disk 1.img", SourceKind.FloppyImage),
                ("Sierra.cue", SourceKind.CdImage),
                ("Loom", SourceKind.Folder),
                ("Monkey Island", SourceKind.Folder),
                ("Doom", SourceKind.Folder),
                ("Prince of Persia", SourceKind.Folder),
                ("Rally", SourceKind.Folder),
                ("Theme", SourceKind.Folder),
            },
            found);
        Assert.True(CollectionScanner.IsCollection(root));
    }

    [Fact]
    public void ASingleGameIsNotACollection()
    {
        using var tmp = BuildCollection();
        Assert.False(CollectionScanner.IsCollection(Path.Combine(tmp.Path, "PC Games", "Theme")));
        Assert.False(CollectionScanner.IsCollection(Path.Combine(tmp.Path, "PC Games", "Rally")));
        Assert.False(CollectionScanner.IsCollection(Path.Combine(tmp.Path, "PC Games", "Prince of Persia")));
    }

    [Fact]
    public void SkipsGamesAlreadyInTheLibrary()
    {
        using var tmp = BuildCollection();
        var root = Path.Combine(tmp.Path, "PC Games");
        var library = new[] { new Game { GameFolder = Path.Combine(root, "Doom") + Path.DirectorySeparatorChar } };
        var entries = CollectionScanner.FindGames(root);
        Assert.True(CollectionScanner.IsInLibrary(entries.Single(e => e.Name == "Doom"), library));
        Assert.False(CollectionScanner.IsInLibrary(entries.Single(e => e.Name == "Theme"), library));
    }

    [Fact]
    public void CreatesReadyAndInstallEntriesWithoutAsking()
    {
        using var tmp = BuildCollection();
        var root = Path.Combine(tmp.Path, "PC Games");
        var gamesFolder = tmp.Dir("Library");
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var theme = CollectionScanner.CreateAutomatically(GameImporter.AnalyzeFolder(Path.Combine(root, "Theme")), IdentifyResult.None, gamesFolder, reserved)!;
        Assert.Equal(GameStatus.Ready, theme.Status);
        Assert.Equal("MAIN.EXE", theme.Executable);
        Assert.Equal("SETUP.EXE", theme.SetupExecutable);
        Assert.Equal(Path.Combine(root, "Theme"), theme.GameFolder);

        var sierra = CollectionScanner.CreateAutomatically(GameImporter.Analyze(Path.Combine(root, "Sierra.cue")), IdentifyResult.None, gamesFolder, reserved)!;
        Assert.Equal(GameStatus.NeedsInstall, sierra.Status);
        Assert.Equal("INSTALL.EXE", sierra.InstallerExecutable);
        Assert.StartsWith(gamesFolder, sierra.GameFolder);

        Assert.Null(CollectionScanner.CreateAutomatically(GameImporter.AnalyzeFolder(Path.Combine(root, "Manuals")), IdentifyResult.None, gamesFolder, reserved));
    }

    [Fact]
    public void IdentifiedGamesGetTheirRealNameAndInstallFoldersNeverCollide()
    {
        using var tmp = BuildCollection();
        var root = Path.Combine(tmp.Path, "PC Games");
        var gamesFolder = tmp.Dir("Library");
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var match = new GameMatch("Theme Park", 1994, "Strategy", "Electronic Arts", 100, MatchKind.Exact, "MAIN.EXE");
        var identity = new IdentifyResult(new[] { match }, true);

        var theme = CollectionScanner.CreateAutomatically(GameImporter.AnalyzeFolder(Path.Combine(root, "Theme")), identity, gamesFolder, reserved)!;
        Assert.Equal(("Theme Park", 1994, "Theme Park"), (theme.Title, theme.Year, theme.DatabaseName));

        var disk = GameImporter.Analyze(Path.Combine(root, "Lemmings Disk 1.img"));
        var a = CollectionScanner.CreateAutomatically(disk, IdentifyResult.None, gamesFolder, reserved)!;
        var b = CollectionScanner.CreateAutomatically(disk, IdentifyResult.None, gamesFolder, reserved)!;
        Assert.NotEqual(a.GameFolder, b.GameFolder);
    }

    [Fact]
    public void PredictsWhatHappensToEachGameBeforeAdding()
    {
        using var tmp = BuildCollection();
        tmp.File(@"PC Games\Setup Only\INSTALL.EXE", 1000);
        tmp.File(@"PC Games\Setup Only\GAME.CAB", 90_000);
        var zip = Path.Combine(tmp.Path, "PC Games", "Ultima.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var name in new[] { "ULTIMA/INSTALL.EXE", "ULTIMA/DATA.LZH" })
            {
                using var w = new StreamWriter(archive.CreateEntry(name).Open());
                w.Write("x");
            }
        }

        var root = Path.Combine(tmp.Path, "PC Games");
        ImportOutcome Outcome(string path) => CollectionScanner.Predict(
            path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? GameImporter.AnalyzeArchive(path) : GameImporter.Analyze(path));

        Assert.Equal(ImportOutcome.Ready, Outcome(Path.Combine(root, "Doom")));
        Assert.Equal(ImportOutcome.Ready, Outcome(Path.Combine(root, "Keen.zip")));
        Assert.Equal(ImportOutcome.NeedsInstall, Outcome(Path.Combine(root, "Setup Only")));
        Assert.Equal(ImportOutcome.NeedsInstall, Outcome(Path.Combine(root, "Sierra.cue")));
        Assert.Equal(ImportOutcome.NeedsInstall, Outcome(zip));
        Assert.Equal(ImportOutcome.NoProgram, Outcome(Path.Combine(root, "Manuals")));
    }
}
