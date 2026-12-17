using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Tests;

public class RemovalTests
{
    [Fact]
    public void OffersTheGameFolderAndItsOriginals()
    {
        using var tmp = new TempDir();
        var games = Path.Combine(tmp.Path, "Games");
        tmp.File(@"Games\Duke\DUKE3D.EXE", 10);
        tmp.File(@"PC Games\Duke Setup\setup_duke3d.exe", 10);
        var game = new Game
        {
            Title = "Duke",
            GameFolder = Path.Combine(games, "Duke"),
            InstallSourceFolder = Path.Combine(tmp.Path, "PC Games", "Duke Setup"),
        };

        var plan = GameRemoval.Plan(game, new[] { game }, games);
        Assert.Equal(2, plan.Count);
        Assert.All(plan, i => Assert.True(i.CanDelete));
        Assert.Equal(RemovalKind.GameFiles, plan[0].Kind);
        Assert.Equal(RemovalKind.Originals, plan[1].Kind);
    }

    [Fact]
    public void NeverOffersFoldersOrFilesThatOtherGamesNeed()
    {
        using var tmp = new TempDir();
        var games = Path.Combine(tmp.Path, "Games");
        tmp.File(@"PC Games\Doom\DOOM.EXE", 10);
        tmp.File(@"PC Games\Doom\Doom II\DOOM2.EXE", 10);
        tmp.File(@"PC Games\shared.iso", 10);
        tmp.Dir(@"Games\x");

        var doom = new Game { Title = "Doom", GameFolder = Path.Combine(tmp.Path, "PC Games", "Doom") };
        doom.CdImages.Add(Path.Combine(tmp.Path, "PC Games", "shared.iso"));
        var doom2 = new Game { Title = "Doom II", GameFolder = Path.Combine(tmp.Path, "PC Games", "Doom", "Doom II") };
        doom2.CdImages.Add(Path.Combine(tmp.Path, "PC Games", "shared.iso"));
        var everything = new Game { Title = "All", GameFolder = games };

        var plan = GameRemoval.Plan(doom, new[] { doom, doom2, everything }, games);
        Assert.Contains(plan, i => i.IsFolder && !i.CanDelete && i.KeptBecause!.Contains("Doom II"));
        Assert.Contains(plan, i => !i.IsFolder && !i.CanDelete && i.KeptBecause!.Contains("Doom II"));
        Assert.DoesNotContain(GameRemoval.Plan(everything, new[] { everything }, games), i => i.CanDelete);
    }

    [Fact]
    public void ACueSheetComesWithItsDataFile()
    {
        using var tmp = new TempDir();
        var cue = Path.Combine(tmp.Path, "CDs", "Game.cue");
        tmp.File(@"CDs\Game.bin", 10);
        File.WriteAllText(cue, "FILE \"Game.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");
        var game = new Game { Title = "Game", GameFolder = Path.Combine(tmp.Path, "missing") };
        game.CdImages.Add(cue);

        var plan = GameRemoval.Plan(game, new[] { game }, Path.Combine(tmp.Path, "Games"));
        Assert.Equal(new[] { "Game.cue", "Game.bin" }, plan.Select(i => Path.GetFileName(i.Path)));
    }
}
