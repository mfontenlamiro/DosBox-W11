using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Tests;

/// <summary>Names as game collections write them: "Captive (1990)(Mindscape Inc)".</summary>
public class ReleaseNameTests
{
    [Theory]
    [InlineData("Captive (1990)(Mindscape Inc)", "Captive", 1990, "Mindscape Inc")]
    [InlineData("A10 Tank Killer Enhanced (1989)(Dynamix)", "A10 Tank Killer Enhanced", 1989, "Dynamix")]
    [InlineData("Castles (1991)(Interplay)(Rev)", "Castles", 1991, "Interplay")]
    [InlineData("Bard's Tale, The (1985)(Electronic Arts)(Disk 1 of 2)[cr]", "The Bard's Tale", 1985, "Electronic Arts")]
    [InlineData("Doom v1.9 (1993)(id Software)[a]", "Doom", 1993, "id Software")]
    [InlineData("Lemmings (199x)(Psygnosis)", "Lemmings", null, "Psygnosis")]
    [InlineData("Wolf3D (1992-05-05)(-)(en)", "Wolf3D", 1992, null)]
    [InlineData("Duke Nukem 3D - Atomic Edition (January 29, 1996)", "Duke Nukem 3D - Atomic Edition", 1996, null)]
    public void SplitsTitleYearAndPublisher(string name, string title, int? year, string? publisher) =>
        Assert.Equal(new ReleaseName(title, year, publisher, true), DosPath.ParseReleaseName(name));

    [Theory]
    [InlineData("Doom")]
    [InlineData("1942 (Arcade)")]
    [InlineData("Lemmings (Disk 1)")]
    [InlineData("(1990)")]
    public void LeavesOtherNamesAlone(string name) =>
        Assert.Equal(new ReleaseName(name, null, null, false), DosPath.ParseReleaseName(name));

    [Theory]
    [InlineData("Captive (1990)(Mindscape Inc)", "Captive")]
    [InlineData("A.G.E. (1991)(Coktel Vision)", "A.G.E.")]
    [InlineData("Bruce Lee Lives The Fall Of Hong Kong Palace (1989)(Software Toolworks)", "Bruce Lee Lives The Fall Of Hong Kong Palace")]
    [InlineData("Theme.Park (1994)(Bullfrog)", "Theme Park")]
    public void MakesTitlesFromReleaseNames(string name, string title) => Assert.Equal(title, DosPath.ToTitle(name));

    private static DosGameDatabase Db() => DosGameDatabase.Parse(new StringReader("""
        game (
        	name "Cadaver"
        	releaseyear "1991"
        	rom ( name "CADAVER.EXE" size 1 crc 00000001 )
        )
        game (
        	name "Cadaver: The Payoff"
        	releaseyear "1992"
        	rom ( name "PAYOFF.EXE" size 2 crc 00000002 )
        )
        game (
        	name "Bruce Lee"
        	releaseyear "1984"
        	rom ( name "BRUCE.EXE" size 3 crc 00000003 )
        )
        game (
        	name "Bruce Lee Lives"
        	releaseyear "1989"
        	rom ( name "BLL.EXE" size 4 crc 00000004 )
        )
        game (
        	name "A-10 Tank Killer"
        	releaseyear "1989"
        	rom ( name "A10.EXE" size 5 crc 00000005 )
        )
        game (
        	name "Captive"
        	releaseyear "1990"
        	rom ( name "CAPTIVE.EXE" size 6 crc 00000006 )
        )
        """));

    [Theory]
    [InlineData("Captive (1990)(Mindscape Inc)", "Captive")]
    [InlineData("Cadaver (1990)(Bitmap Brothers)", "Cadaver")]
    [InlineData("Bruce Lee Lives The Fall Of Hong Kong Palace (1989)(Software Toolworks)", "Bruce Lee Lives")]
    [InlineData("A10 Tank Killer Enhanced (1989)(Dynamix)", "A-10 Tank Killer")]
    public void RecognisesGamesByTheirReleaseName(string folderName, string expected)
    {
        using var tmp = new TempDir();
        var dir = tmp.Dir(folderName);
        tmp.File(Path.Combine(folderName, "GAME.EXE"), 100);

        var a = GameImporter.AnalyzeFolder(dir);
        var result = GameIdentifier.Identify(Db(), a);
        Assert.Equal(expected, result.Confident?.Name);
    }

    [Fact]
    public void NewGamesKeepTheYearAndPublisherFromTheirName()
    {
        using var tmp = new TempDir();
        var dir = tmp.Dir("Captive (1990)(Mindscape Inc)");
        tmp.File(Path.Combine("Captive (1990)(Mindscape Inc)", "CAPTIVE.EXE"), 100);

        var a = GameImporter.AnalyzeFolder(dir);
        var game = GameImporter.CreateGame(a, a.SuggestedTitle, dir, false, "CAPTIVE.EXE", null, null);
        Assert.Equal(("Captive", 1990, "Mindscape Inc"), (game.Title, game.Year, game.Publisher));
    }

    [Fact]
    public void CleansTitlesAddedByEarlierVersions()
    {
        var game = new Game { Title = "Captive (1990)(Mindscape Inc)" };
        Assert.True(GameImporter.CleanReleaseName(game));
        Assert.Equal(("Captive", 1990, "Mindscape Inc"), (game.Title, game.Year, game.Publisher));
        Assert.False(GameImporter.CleanReleaseName(game));
    }
}
