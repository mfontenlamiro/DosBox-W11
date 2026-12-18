using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Tests;

public class DetectionTests
{
    [Theory]
    [InlineData("DOOM.EXE", true)]
    [InlineData("doom", true)]
    [InlineData("MONKEY~1", true)]
    [InlineData("Monkey Island", false)]
    [InlineData("LONGNAME1.EXE", false)]
    [InlineData("A.B.C", false)]
    [InlineData("GAME.TOOL", false)]
    [InlineData("", false)]
    public void Validates83Names(string name, bool expected) => Assert.Equal(expected, DosPath.IsValid83(name));

    [Theory]
    [InlineData("monkey_island-2", "Monkey Island 2")]
    [InlineData("DOOM", "Doom")]
    [InlineData("ultima_vii", "Ultima VII")]
    [InlineData("Commander Keen", "Commander Keen")]
    [InlineData("My CD Game", "My CD Game")]
    [InlineData("THE DIG", "The Dig")]
    [InlineData("space quest iv", "Space Quest IV")]
    public void MakesReadableTitles(string raw, string expected) => Assert.Equal(expected, DosPath.ToTitle(raw));

    [Fact]
    public void PicksMainGameOverSetupAndUtilities()
    {
        var files = new[]
        {
            new MediaFile("SETUP.EXE", 40_000),
            new MediaFile("DOOM.EXE", 700_000),
            new MediaFile("DOS4GW.EXE", 260_000),
            new MediaFile("README.EXE", 30_000),
            new MediaFile("INSTALL.EXE", 50_000),
        };

        var ranked = ExecutableScanner.Rank(files, "Doom");
        Assert.Equal("DOOM.EXE", ExecutableScanner.BestGame(ranked)!.RelativePath);
        Assert.Equal("SETUP.EXE", ExecutableScanner.BestSetup(ranked)!.RelativePath);
        Assert.Equal("INSTALL.EXE", ExecutableScanner.BestInstaller(ranked)!.RelativePath);
        Assert.Equal(ExecutableRole.Utility, ranked.Single(c => c.FileName == "DOS4GW.EXE").Role);
    }

    [Fact]
    public void FallsBackToUtilityWhenNothingLooksLikeAGame()
    {
        var files = new[] { new MediaFile("VIEWER.EXE", 90_000), new MediaFile("SETUP.EXE", 30_000) };
        Assert.Equal("VIEWER.EXE", ExecutableScanner.BestGame(ExecutableScanner.Rank(files, "x"))!.RelativePath);
    }

    [Fact]
    public void PrefersLauncherBatchFiles()
    {
        var files = new[]
        {
            new MediaFile("PLAY.BAT", 100),
            new MediaFile("ENGINE.EXE", 30_000),
        };

        var best = ExecutableScanner.BestGame(ExecutableScanner.Rank(files, "Something"));
        Assert.Equal("PLAY.BAT", best!.RelativePath);
    }

    [Fact]
    public void PrefersExecutableMatchingFolderName()
    {
        var files = new[]
        {
            new MediaFile("TOOLS.EXE", 400_000),
            new MediaFile("KEEN4E.EXE", 200_000),
        };

        var best = ExecutableScanner.BestGame(ExecutableScanner.Rank(files, "keen4"));
        Assert.Equal("KEEN4E.EXE", best!.RelativePath);
    }

    [Theory]
    [InlineData(2048, 0)]
    [InlineData(2352, 16)]
    [InlineData(2352, 24)]
    public void ReadsIsoFileListInAllSectorLayouts(int sectorSize, int offset)
    {
        var iso = ImageBuilders.BuildIso(
            new[] { ("INSTALL.EXE", 50_000), ("README.TXT", 2000) },
            "GAME",
            new[] { ("GAME.EXE", 600_000) },
            sectorSize,
            offset);

        using var ms = new MemoryStream(iso);
        var files = DiscImageReader.ListFiles(ms);
        Assert.Contains(files, f => f.RelativePath == "INSTALL.EXE" && f.Size == 50_000);
        Assert.Contains(files, f => f.RelativePath == "README.TXT");
        Assert.Contains(files, f => f.RelativePath == "GAME\\GAME.EXE");
    }

    [Fact]
    public void AnalyzesCueBinImageAndFindsInstaller()
    {
        using var tmp = new TempDir();
        var bin = Path.Combine(tmp.Path, "Space Quest 4.bin");
        File.WriteAllBytes(bin, ImageBuilders.BuildIso(new[] { ("INSTALL.EXE", 50_000), ("SIERRA.EXE", 300_000) }, sectorSize: 2352, offset: 16));
        var cue = tmp.File("Space Quest 4.cue", text: "FILE \"Space Quest 4.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");

        var analysis = GameImporter.Analyze(cue);
        Assert.Equal(SourceKind.CdImage, analysis.Kind);
        Assert.True(analysis.NeedsInstall);
        Assert.Equal("INSTALL.EXE", analysis.SuggestedInstaller!.RelativePath);
        Assert.Equal("Space Quest 4", analysis.SuggestedTitle);
        Assert.Equal(cue, analysis.CdImages.Single());
    }

    [Fact]
    public void ReadsFloppyRootDirectory()
    {
        var img = ImageBuilders.BuildFloppy(new[] { ("INSTALL", "EXE", 30_000), ("DISK1", "", 0), ("GAME", "DAT", 400_000) });
        var files = DiscImageReader.ListFloppyFiles(img);
        Assert.Equal(new[] { "INSTALL.EXE", "DISK1", "GAME.DAT" }, files.Select(f => f.RelativePath));
    }

    [Fact]
    public void GroupsMultiDiskFloppySets()
    {
        using var tmp = new TempDir();
        var disk = ImageBuilders.BuildFloppy(new[] { ("INSTALL", "EXE", 30_000) });
        File.WriteAllBytes(Path.Combine(tmp.Path, "Lemmings (Disk 1).img"), disk);
        File.WriteAllBytes(Path.Combine(tmp.Path, "Lemmings (Disk 2).img"), disk);
        File.WriteAllBytes(Path.Combine(tmp.Path, "Other.img"), disk);

        var a = GameImporter.Analyze(Path.Combine(tmp.Path, "Lemmings (Disk 2).img"));
        Assert.Equal(SourceKind.FloppyImage, a.Kind);
        Assert.Equal("Lemmings", a.SuggestedTitle);
        Assert.Equal(2, a.FloppyImages.Count);
        Assert.EndsWith("(Disk 1).img", a.FloppyImages[0]);
        Assert.True(a.NeedsInstall);
    }

    [Fact]
    public void AnalyzesReadyToPlayFolder()
    {
        using var tmp = new TempDir();
        var folder = tmp.Dir("COMMANDER KEEN");
        tmp.File("COMMANDER KEEN/KEEN1.EXE", 90_000);
        tmp.File("COMMANDER KEEN/README.EXE", 10_000);
        tmp.File("COMMANDER KEEN/cover.jpg", 10);

        var a = GameImporter.Analyze(folder);
        Assert.False(a.NeedsInstall);
        Assert.Equal("KEEN1.EXE", a.SuggestedGame!.RelativePath);
        Assert.EndsWith("cover.jpg", a.CoverImage);
        Assert.Equal("Commander Keen", a.SuggestedTitle);
    }

    [Fact]
    public void PrefersBatchFileThatGivesTheGameItsOptions()
    {
        // Ivan "Ironman" Stewart's Super Off Road: GAME.EXE only prints its options when started on its own.
        using var tmp = new TempDir();
        var folder = tmp.Dir("Super Off Road");
        tmp.File("Super Off Road/GAME.EXE", 76_256);
        tmp.File("Super Off Road/EGA.EXE", 26_872);
        tmp.File("Super Off Road/READKEY.EXE", 604);
        tmp.File("Super Off Road/IRONMAN.BAT", text:
            "echo off\r\ncls\r\necho 4. VGA\r\n:KeyLoop\r\nreadkey\r\nif errorlevel 4 goto VGA\r\ngoto KeyLoop\r\n" +
            ":VGA\r\ngame /vga\r\ngoto END\r\n:END\r\necho Thankyou for playing\r\n");

        var a = GameImporter.Analyze(folder);
        Assert.Equal("IRONMAN.BAT", a.SuggestedGame!.RelativePath);
    }

    [Fact]
    public void KeepsExecutableWhenBatchFilePassesNoOptionsOfItsOwn()
    {
        using var tmp = new TempDir();
        var folder = tmp.Dir("Racer");
        tmp.File("Racer/GAME.EXE", 76_256);
        tmp.File("Racer/CHEAT.BAT", text: "@echo off\r\nrem start the game\r\ngame %1 %2 > nul\r\n");
        tmp.File("Racer/OTHER.BAT", text: "@echo off\r\nunrelated /x\r\n");

        var a = GameImporter.Analyze(folder);
        Assert.Equal("GAME.EXE", a.SuggestedGame!.RelativePath);
    }

    [Fact]
    public void DetectsInstallerFolder()
    {
        using var tmp = new TempDir();
        var folder = tmp.Dir("XCOM_CD");
        tmp.File("XCOM_CD/INSTALL.EXE", 60_000);
        tmp.File("XCOM_CD/GAME.CAB", 6_000_000);

        var a = GameImporter.Analyze(folder);
        Assert.True(a.NeedsInstall);
        Assert.Equal("INSTALL.EXE", a.SuggestedInstaller!.RelativePath);

        var game = GameImporter.CreateGame(a, "X-COM", Path.Combine(tmp.Path, "Installed"), true, null, null, "INSTALL.EXE");
        Assert.Equal(GameStatus.NeedsInstall, game.Status);
        Assert.Equal(folder, game.InstallSourceFolder);
        Assert.Equal(folder, game.CdFolder);
    }

    [Fact]
    public async Task ExtractsZipFlatteningSingleTopFolder()
    {
        using var tmp = new TempDir();
        var src = tmp.Dir("src/PRINCE");
        tmp.File("src/PRINCE/PRINCE.EXE", 100);
        tmp.File("src/PRINCE/DATA/LEVEL1.DAT", 100);
        var zip = Path.Combine(tmp.Path, "prince.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(tmp.Path, "src"), zip);

        var dest = Path.Combine(tmp.Path, "out");
        await GameImporter.ExtractArchiveAsync(zip, dest);
        Assert.True(File.Exists(Path.Combine(dest, "PRINCE.EXE")));
        Assert.True(File.Exists(Path.Combine(dest, "DATA", "LEVEL1.DAT")));
    }

    [Fact]
    public void NaturalSortOrdersDiskNumbers()
    {
        var list = new[] { "Disk 10.img", "Disk 2.img", "Disk 1.img" }.OrderBy(x => x, NaturalStringComparer.Instance).ToArray();
        Assert.Equal(new[] { "Disk 1.img", "Disk 2.img", "Disk 10.img" }, list);
    }

    /// <summary>A minimal MZ file with a new-style header ("PE" with a subsystem, "NE" with a target OS, or "LE").</summary>
    private static byte[] Exe(string kind, int value)
    {
        var data = new byte[0x200];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(data, 0x3C);
        data[0x80] = (byte)kind[0];
        data[0x81] = (byte)kind[1];
        if (kind == "PE")
        {
            BitConverter.GetBytes((ushort)value).CopyTo(data, 0x80 + 24 + 68);
        }
        else if (kind == "NE")
        {
            data[0x80 + 0x36] = (byte)value;
        }

        return data;
    }

    [Fact]
    public void RecognisesWindowsProgramsAndLeavesThemOut()
    {
        using var tmp = new TempDir();
        var dir = Path.Combine(tmp.Path, "Descent 3");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "SETUP.EXE"), Exe("PE", 2));      // Windows GUI
        File.WriteAllBytes(Path.Combine(dir, "WINSTALL.EXE"), Exe("NE", 2));   // Windows 3.x
        Assert.True(ExecutableScanner.IsWindowsProgram(Path.Combine(dir, "SETUP.EXE")));
        Assert.True(ExecutableScanner.IsWindowsProgram(Path.Combine(dir, "WINSTALL.EXE")));

        var a = GameImporter.AnalyzeFolder(dir);
        Assert.Empty(a.Candidates);
        Assert.Equal(2, a.WindowsPrograms.Count);
        Assert.Equal(ImportOutcome.WindowsOnly, CollectionScanner.Predict(a));

        // DOS programs, including DOS-extended ones, are kept.
        File.WriteAllBytes(Path.Combine(dir, "DOOM.EXE"), Exe("LE", 0));
        File.WriteAllBytes(Path.Combine(dir, "WDOSX.EXE"), Exe("PE", 3));
        Assert.False(ExecutableScanner.IsWindowsProgram(Path.Combine(dir, "DOOM.EXE")));
        Assert.False(ExecutableScanner.IsWindowsProgram(Path.Combine(dir, "WDOSX.EXE")));
        Assert.Equal(ImportOutcome.Ready, CollectionScanner.Predict(GameImporter.AnalyzeFolder(dir)));
    }

    [Theory]
    [InlineData("Duke Nukem 3D - Atomic Edition (January 29, 1996)", "Duke Nukem 3D - Atomic Edition", 1996)]
    [InlineData("Theme Park (1994)", "Theme Park", 1994)]
    [InlineData("MegaRace 1+2 (March 1994)", "MegaRace 1+2", 1994)]
    [InlineData("Doom", "Doom", null)]
    [InlineData("1942 (Arcade)", "1942 (Arcade)", null)]
    public void SplitsReleaseDatesOffNames(string name, string expected, int? year)
    {
        Assert.Equal((expected, year), DosPath.SplitYear(name));
    }

    [Fact]
    public void FolderTitlesLoseTheirReleaseDate()
    {
        Assert.Equal("Duke Nukem 3D Atomic Edition", DosPath.ToTitle("Duke Nukem 3D - Atomic Edition (January 29, 1996)"));
        Assert.Equal("SimCity 2000 Special Edition", DosPath.ToTitle("SimCity 2000 Special Edition (February 28, 1995)"));
    }

    [Fact]
    public void RecognisesGogInstallersAndTellsDosFromWindowsGames()
    {
        using var tmp = new TempDir();
        var duke = Path.Combine(tmp.Path, "Duke Nukem 3D - Atomic Edition (January 29, 1996)");
        var descent = Path.Combine(tmp.Path, "Descent 3 + Expansion (December 10, 2000)");
        Directory.CreateDirectory(Path.Combine(duke, "duke_sms_tones"));
        Directory.CreateDirectory(descent);
        File.WriteAllBytes(Path.Combine(duke, "setup_duke3d.exe"), Exe("PE", 2));
        File.WriteAllBytes(Path.Combine(duke, "setup_duke3d_dlc.exe"), Exe("PE", 2)[..0x100]); // smaller: a DLC
        File.WriteAllBytes(Path.Combine(descent, "setup_descent_3.exe"), Exe("PE", 2));

        var a = GameImporter.AnalyzeFolder(duke);
        Assert.Equal("setup_duke3d.exe", a.GogInstaller);
        Assert.Equal(1996, a.YearInName);
        Assert.Equal("Duke Nukem 3D Atomic Edition", a.SuggestedTitle);
        Assert.Equal(ImportOutcome.NeedsInstall, CollectionScanner.Predict(a));

        var game = CollectionScanner.CreateAutomatically(a, Core.Metadata.IdentifyResult.None, Path.Combine(tmp.Path, "Games"), new HashSet<string>())!;
        Assert.Equal(GameStatus.NeedsInstall, game.Status);
        Assert.True(game.WindowsInstaller);
        Assert.Equal("setup_duke3d.exe", game.InstallerExecutable);
        Assert.Equal(duke, game.InstallSourceFolder);
        Assert.Null(game.CdFolder);

        var d = GameImporter.AnalyzeFolder(descent);
        Assert.Equal(ImportOutcome.WindowsOnly, CollectionScanner.Predict(d));
        Assert.Null(CollectionScanner.CreateAutomatically(d, Core.Metadata.IdentifyResult.None, Path.Combine(tmp.Path, "Games"), new HashSet<string>()));
    }

    [Fact]
    public void UpgradesGogInstallersAddedByEarlierVersions()
    {
        using var tmp = new TempDir();
        var duke = Path.Combine(tmp.Path, "Duke Nukem 3D - Atomic Edition (January 29, 1996)");
        var descent = Path.Combine(tmp.Path, "Descent 3 + Expansion (December 10, 2000)");
        Directory.CreateDirectory(duke);
        Directory.CreateDirectory(descent);
        File.WriteAllBytes(Path.Combine(duke, "setup_duke3d.exe"), Exe("PE", 2));
        File.WriteAllBytes(Path.Combine(descent, "setup_descent_3.exe"), Exe("PE", 2));

        Game Old(string folder, string setup, string title) => new()
        {
            Title = title,
            Status = GameStatus.NeedsInstall,
            InstallSourceFolder = folder,
            InstallerExecutable = setup,
            CdFolder = folder,
            IsWindowsGame = true,
            AutoInstallFailed = true,
        };

        var g = Old(duke, "setup_duke3d.exe", "Duke Nukem 3D Atomic Edition (January 29, 1996)");
        Assert.True(CollectionScanner.UpgradeGogInstaller(g));
        Assert.True(g.WindowsInstaller);
        Assert.False(g.IsWindowsGame);
        Assert.False(g.AutoInstallFailed);
        Assert.Null(g.CdFolder);
        Assert.Equal("Duke Nukem 3D Atomic Edition", g.Title);
        Assert.Equal(1996, g.Year);
        Assert.False(CollectionScanner.UpgradeGogInstaller(g)); // only once

        var w = Old(descent, "setup_descent_3.exe", "Descent 3 + Expansion (December 10, 2000)");
        Assert.True(CollectionScanner.UpgradeGogInstaller(w));
        Assert.True(w.IsWindowsGame);
    }
}
