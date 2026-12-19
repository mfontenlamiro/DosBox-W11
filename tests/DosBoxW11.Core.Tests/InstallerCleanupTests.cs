using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Tests;

public class InstallerCleanupTests
{
    [Fact]
    public void DeletesTheExtractedInstallerOnceTheGameIsInstalled()
    {
        using var tmp = new TempDir();
        var installers = Path.Combine(tmp.Path, "Games", "Installers");
        tmp.File(@"Games\Installers\Heretic\INSTALL.EXE", 100);
        tmp.File(@"Games\Installers\Heretic\DATA\HERETIC.DAT", 1000);
        tmp.File(@"Games\Heretic\HERETIC\HERETIC.EXE", 2000);
        var game = new Game
        {
            Title = "Heretic",
            GameFolder = Path.Combine(tmp.Path, "Games", "Heretic"),
            InstallSourceFolder = Path.Combine(installers, "Heretic"),
            CdFolder = Path.Combine(installers, "Heretic"),
            InstallMedia = InstallMediaKind.CdRom,
        };

        Assert.Equal(InstallerCleanupResult.Deleted, InstallerCleanup.Run(game, installers));
        Assert.False(Directory.Exists(installers)); // the empty Installers folder goes too
        Assert.True(File.Exists(Path.Combine(game.GameFolder, "HERETIC", "HERETIC.EXE")));
        Assert.Null(game.InstallSourceFolder);
        Assert.Null(game.CdFolder);
    }

    [Fact]
    public void KeepsTheCdOfGamesThatPlayFromIt()
    {
        using var tmp = new TempDir();
        var installers = Path.Combine(tmp.Path, "Games", "Installers");
        var big = tmp.File(@"Games\Installers\Phantasmagoria\DATA.RES", 1);
        using (var f = new FileStream(big, FileMode.Open))
        {
            f.SetLength(80L * 1024 * 1024);
        }

        tmp.File(@"Games\Installers\Phantasmagoria\INSTALL.EXE", 100);
        tmp.File(@"Games\Phantasmagoria\SIERRA\SCIV.EXE", 5000);
        var source = Path.Combine(installers, "Phantasmagoria");
        var game = new Game
        {
            Title = "Phantasmagoria",
            GameFolder = Path.Combine(tmp.Path, "Games", "Phantasmagoria"),
            InstallSourceFolder = source,
            CdFolder = source,
            InstallMedia = InstallMediaKind.CdRom,
        };

        Assert.Equal(InstallerCleanupResult.KeptAsCd, InstallerCleanup.Run(game, installers));
        var cd = Path.Combine(game.GameFolder, "CD");
        Assert.Equal(cd, game.CdFolder);
        Assert.True(File.Exists(Path.Combine(cd, "DATA.RES")));
        Assert.False(Directory.Exists(source));
    }

    [Fact]
    public void LeavesInstallersTheLauncherDidNotExtract()
    {
        using var tmp = new TempDir();
        tmp.File(@"PC Games\Duke Setup\INSTALL.EXE", 10);
        tmp.File(@"Games\Duke\DUKE3D.EXE", 10);
        var game = new Game
        {
            Title = "Duke",
            GameFolder = Path.Combine(tmp.Path, "Games", "Duke"),
            InstallSourceFolder = Path.Combine(tmp.Path, "PC Games", "Duke Setup"),
        };

        Assert.Equal(InstallerCleanupResult.None, InstallerCleanup.Run(game, Path.Combine(tmp.Path, "Games", "Installers")));
        Assert.True(File.Exists(Path.Combine(game.InstallSourceFolder!, "INSTALL.EXE")));
    }

    [Theory]
    [InlineData(InstallMediaKind.CdRom, 600, 20, true)]   // small install from a big CD
    [InlineData(InstallMediaKind.CdRom, 600, 500, false)] // everything was copied
    [InlineData(InstallMediaKind.CdRom, 10, 2, false)]    // small "CD": a plain installer
    [InlineData(InstallMediaKind.Floppy, 600, 20, false)]
    public void TellsWhetherTheGamePlaysFromItsCd(InstallMediaKind media, long sourceMb, long installedMb, bool expected) =>
        Assert.Equal(expected, InstallerCleanup.PlaysFromCd(new Game { InstallMedia = media }, sourceMb << 20, installedMb << 20));
}
