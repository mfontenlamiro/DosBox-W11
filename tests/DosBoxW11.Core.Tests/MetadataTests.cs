using System.Globalization;
using System.Text;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Tests;

public class EraTests
{
    [Theory]
    [InlineData(1982, 300)]
    [InlineData(1985, 700)]
    [InlineData(1990, 6000)]
    [InlineData(1993, 25000)]
    [InlineData(1994, 25000)] // Theme Park: a 486DX/2 66, not a Pentium
    [InlineData(1995, 50000)]
    [InlineData(1997, 100000)]
    [InlineData(2003, 200000)]
    public void MapsReleaseYearToPeriodPc(int year, int cycles) =>
        Assert.Equal(cycles, PcEras.ForYear(year)!.Cycles);

    [Fact]
    public void UnknownYearHasNoEra() => Assert.Null(PcEras.ForYear(null));

    private static Dictionary<(string, string), string> Config(Game game, AppSettings app, EngineKind engine)
    {
        using var tmp = new TempDir();
        var plan = LaunchPlanBuilder.Build(game, app, new AppPaths(tmp.Path), @"C:\x\dosbox.exe", engine, LaunchMode.Play);
        return IniDocument.Parse(plan.ConfigText, out _).ToDictionary(v => (v.Section, v.Key), v => v.Value);
    }

    private static Game ThemePark(int? year) => new() { Title = "Theme Park", Year = year, GameFolder = @"C:\Games\Theme", Executable = "MAIN.EXE" };

    [Fact]
    public void EraModeIsTheDefaultAndFixesTheSpeed()
    {
        var app = new AppSettings();
        Assert.Equal(CpuSpeedMode.Era, app.DefaultGameSettings.CpuSpeed);

        var config = Config(ThemePark(1994), app, EngineKind.Staging);
        Assert.Equal("25000", config[("cpu", "cpu_cycles")]);
        Assert.Equal("auto", config[("cpu", "cpu_cycles_protected")]); // protected-mode games get the same PC

        Assert.Equal("fixed 25000", Config(ThemePark(1994), app, EngineKind.DosBoxX)[("cpu", "cycles")]);
    }

    [Fact]
    public void EraModeWithoutYearLeavesSpeedToDosBox()
    {
        var config = Config(ThemePark(null), new AppSettings(), EngineKind.Staging);
        Assert.False(config.ContainsKey(("cpu", "cpu_cycles")));
        Assert.Equal("auto", Config(ThemePark(null), new AppSettings(), EngineKind.Classic)[("cpu", "cycles")]);
    }

    [Fact]
    public void UpgradeMovesOldAutomaticSpeedToEraMode()
    {
        var app = new AppSettings();
        app.DefaultGameSettings.CpuSpeed = CpuSpeedMode.Auto;
        var custom = new Game { CustomSettings = new GameSettings { CpuSpeed = CpuSpeedMode.Auto } };
        var fixedGame = new Game { CustomSettings = new GameSettings { CpuSpeed = CpuSpeedMode.Fixed } };

        Assert.True(app.Upgrade(new[] { custom, fixedGame }));
        Assert.Equal(CpuSpeedMode.Era, app.DefaultGameSettings.CpuSpeed);
        Assert.Equal(CpuSpeedMode.Era, custom.CustomSettings.CpuSpeed);
        Assert.Equal(CpuSpeedMode.Fixed, fixedGame.CustomSettings.CpuSpeed);

        // Only once: a later choice of "DOSBox default" is kept.
        app.DefaultGameSettings.CpuSpeed = CpuSpeedMode.Auto;
        Assert.False(app.Upgrade(Array.Empty<Game>()));
        Assert.Equal(CpuSpeedMode.Auto, app.DefaultGameSettings.CpuSpeed);
    }

    [Fact]
    public void UpgradeSurvivesJsonRoundTrip()
    {
        using var tmp = new TempDir();
        var paths = new AppPaths(tmp.Path);
        paths.EnsureCreated();
        File.WriteAllText(paths.SettingsFile, """{ "DefaultGameSettings": { "CpuSpeed": "Auto" } }""");
        var store = new LibraryStore(paths);
        var app = store.LoadSettings();
        Assert.Equal(0, app.SettingsVersion);
        Assert.True(app.Upgrade(Array.Empty<Game>()));
        store.SaveSettings(app);
        var reloaded = store.LoadSettings();
        Assert.Equal(CpuSpeedMode.Era, reloaded.DefaultGameSettings.CpuSpeed);
        Assert.False(reloaded.Upgrade(Array.Empty<Game>()));
    }
}

public class GameDatabaseTests
{
    [Fact]
    public void Crc32MatchesTheStandardCheckValue() =>
        Assert.Equal(0xCBF43926u, Crc32.Compute(Encoding.ASCII.GetBytes("123456789")));

    private static readonly byte[] ThemeParkMain = Encoding.ASCII.GetBytes("Theme Park main program, Bullfrog 1994");
    private static readonly byte[] HospitalMain = Encoding.ASCII.GetBytes("Theme Hospital main program");

    private static string Hex(byte[] data) => Crc32.Compute(data).ToString("X8", CultureInfo.InvariantCulture);

    private static DosGameDatabase SampleDb() => DosGameDatabase.Parse(new StringReader($$"""
        clrmamepro (
        	name "DOS"
        	version "2026.12.12"
        )

        game (
        	name "Theme Park"
        	genre "Strategy"
        	releaseyear "1994"
        	developer "Electronic Arts"
        	rom ( name "MAIN.EXE" size {{ThemeParkMain.Length}} crc {{Hex(ThemeParkMain)}} )
        )

        game (
        	name "Theme Park"
        	genre "Strategy"
        	releaseyear "1994"
        	developer "Electronic Arts"
        	rom ( name "disk1.ima" size 1474560 crc 323928F5 )
        )

        game (
        	name "Theme Park (Demo)"
        	genre "Strategy"
        	releaseyear "1994"
        	developer "Electronic Arts"
        	rom ( name "MAIN.EXE" size 539151 crc 56EFE1F0 )
        )

        game (
        	name "Theme Hospital"
        	genre "Simulation / Strategy"
        	releaseyear "1997"
        	developer "Electronic Arts"
        	rom ( name "HOSPITAL.EXE" size {{HospitalMain.Length}} crc {{Hex(HospitalMain)}} )
        )

        game (
        	name "Theme Park Mystery"
        	genre "Adventure"
        	releaseyear "1990"
        	developer "Konami"
        	rom ( name "Z.EXE" size 62843 crc 1CF401BA )
        )

        game (
        	name "Lion King, The"
        	genre "Action"
        	releaseyear "1994"
        	developer "Virgin Interactive Entertainment"
        	rom ( name "LIONKING.EXE" size 1000 crc 12345678 )
        )

        game (
        	name "Monkey Island 2: LeChuck's Revenge"
        	genre "Adventure"
        	releaseyear "1991"
        	developer "Lucasfilm Games"
        	rom ( name "MONKEY2.EXE" size 2000 crc 87654321 )
        )
        """));

    [Fact]
    public void ParsesTheDatabase()
    {
        var db = SampleDb();
        Assert.Equal("2026.12.12", db.Version);
        Assert.Equal(7, db.Entries.Count);
        Assert.Equal(6, db.GameCount);
        var tp = db.Entries[0];
        Assert.Equal(("Theme Park", 1994, "Strategy", "Electronic Arts", "MAIN.EXE"), (tp.Name, tp.Year, tp.Genre, tp.Developer, tp.RomName));
        Assert.Equal(0x323928F5u, db.Entries[1].RomCrc);
    }

    [Fact]
    public void IdentifiesFolderByExactFileContentWhateverTheFolderIsCalled()
    {
        using var tmp = new TempDir();
        var folder = tmp.Dir("Theme");
        File.WriteAllBytes(Path.Combine(folder, "MAIN.EXE"), ThemeParkMain);
        tmp.File(@"Theme\SETUP.EXE", 100);

        var analysis = GameImporter.AnalyzeFolder(folder);
        var result = GameIdentifier.Identify(SampleDb(), analysis);

        Assert.True(result.IsConfident);
        Assert.Equal("Theme Park", result.Best!.Title);
        Assert.Equal(MatchKind.Exact, result.Best.Kind);
        Assert.Equal("MAIN.EXE", result.Best.MatchedFile);
        Assert.Equal(1994, result.Best.Year);
    }

    [Fact]
    public void ExactMatchWorksForRenamedFiles()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Dir("x"), "HOSP.EXE");
        File.WriteAllBytes(file, HospitalMain);
        var result = SampleDb().Identify(DosGameDatabase.CollectFiles(Path.Combine(tmp.Path, "x")), new[] { "x" });
        Assert.Equal("Theme Hospital", result.Confident?.Name);
    }

    [Fact]
    public void FolderNameAndProgramNameIdentifyOtherVersions()
    {
        // "Theme" folder with a MAIN.EXE that is not in the database (another version of the game).
        var files = new[] { new HostFile("MAIN.EXE", 123456, null) };
        var result = SampleDb().Identify(files, new[] { "Theme", "MAIN" });
        Assert.True(result.IsConfident);
        Assert.Equal("Theme Park", result.Best!.Name);
    }

    [Fact]
    public void AmbiguousNamesAreOnlySuggested()
    {
        var result = SampleDb().Identify(Array.Empty<HostFile>(), new[] { "Theme" });
        Assert.False(result.IsConfident);
        Assert.Contains(result.Matches, m => m.Name == "Theme Park");
        Assert.Contains(result.Matches, m => m.Name == "Theme Hospital");
        Assert.True(result.Matches.ToList().FindIndex(m => m.Name == "Theme Park (Demo)") > result.Matches.ToList().FindIndex(m => m.Name == "Theme Park"));
    }

    [Fact]
    public void FilesInsideDiscImagesMatchByNameAndSize()
    {
        var files = new[] { new HostFile(@"THEME\MAIN.EXE", ThemeParkMain.Length, null) };
        var result = SampleDb().Identify(files, new[] { "GAMECD" });
        Assert.Equal(MatchKind.FileSize, result.Best!.Kind);
        Assert.Equal("Theme Park", result.Confident?.Name);
    }

    [Fact]
    public void GenericNamesIdentifyNothing()
    {
        var result = SampleDb().Identify(Array.Empty<HostFile>(), new[] { "PC Games", "Games", "MAIN" });
        Assert.Null(result.Confident);
    }

    [Theory]
    [InlineData("The Lion King", "Lion King, The")]
    [InlineData("LIONKING", "Lion King, The")]
    [InlineData("Monkey Island 2", "Monkey Island 2: LeChuck's Revenge")]
    public void MatchesCommonFolderNames(string folder, string expected) =>
        Assert.Equal(expected, SampleDb().Identify(Array.Empty<HostFile>(), new[] { folder }).Best?.Name);

    [Fact]
    public void SearchFindsGamesByName()
    {
        var results = SampleDb().Search("theme");
        Assert.Equal(new[] { "Theme Hospital", "Theme Park", "Theme Park Mystery" }, results.Take(3).Select(r => r.Name).OrderBy(n => n));
        Assert.Equal("Lion King, The", SampleDb().Search("lion king").First().Name);
    }

    [Theory]
    [InlineData("Lion King, The", "The Lion King")]
    [InlineData("11th Hour, The", "The 11th Hour")]
    [InlineData("Dig, The: Director's Cut", "The Dig: Director's Cut")]
    [InlineData("Theme Park", "Theme Park")]
    public void DisplayTitleMovesArticlesToTheFront(string name, string title) =>
        Assert.Equal(title, DosGameDatabase.DisplayTitle(name));

    [Fact]
    public void ThumbnailNamesFollowLibretroRules()
    {
        Assert.Equal("Monkey Island 2_ LeChuck's Revenge", DosGameDatabase.ThumbnailName("Monkey Island 2: LeChuck's Revenge"));
        Assert.Equal(
            "https://raw.githubusercontent.com/libretro-thumbnails/DOS/master/Named_Boxarts/Theme%20Park.png",
            GameInfoClient.ArtworkUrl(ArtworkKind.Boxart, "Theme Park"));
    }

    [Fact]
    public void ApplyCopiesDatabaseFactsIntoTheGame()
    {
        var game = new Game { Title = "Theme" };
        GameIdentifier.Apply(game, SampleDb().Find("Lion King, The")!);
        Assert.Equal(("The Lion King", "Lion King, The", 1994, "Action"), (game.Title, game.DatabaseName, game.Year, game.Genre));
    }

    [Fact]
    public void IdentifiesAZipArchiveWithoutExtractingIt()
    {
        using var tmp = new TempDir();
        var zip = Path.Combine(tmp.Path, "TP.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            using var s = archive.CreateEntry("TP/MAIN.EXE").Open();
            s.Write(ThemeParkMain);
        }

        var analysis = GameImporter.AnalyzeArchive(zip);
        Assert.Equal(SourceKind.Archive, analysis.Kind);
        Assert.Equal(@"MAIN.EXE", analysis.SuggestedGame!.RelativePath);
        Assert.Equal(ImportOutcome.Ready, CollectionScanner.Predict(analysis));

        var result = GameIdentifier.Identify(SampleDb(), analysis);
        Assert.Equal("Theme Park", result.Confident!.Title);
        Assert.Equal(MatchKind.Exact, result.Confident.Kind);
        Assert.False(Directory.Exists(Path.Combine(tmp.Path, "TP")));
    }
}
