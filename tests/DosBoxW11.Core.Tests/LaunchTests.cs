using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Tests;

public class LaunchTests
{
    private static Game SampleGame() => new()
    {
        Title = "Doom",
        GameFolder = @"C:\Games\Doom",
        Executable = @"GAMES\DOOM\DOOM.EXE",
        ExecutableArguments = "-warp 1 1",
        SetupExecutable = @"GAMES\DOOM\SETUP.EXE",
    };

    [Fact]
    public void PlayAutoexecMountsAndRunsGameThenExits()
    {
        var lines = LaunchPlanBuilder.BuildAutoexec(SampleGame(), LaunchMode.Play, EngineKind.Staging);
        Assert.Equal(new[]
        {
            "@echo off",
            "mount c \"C:\\Games\\Doom\"",
            "C:",
            "cd \\GAMES\\DOOM",
            "DOOM.EXE -warp 1 1",
            "exit",
        }, lines);
    }

    [Fact]
    public void SetupModeRunsSetupProgramWithoutGameArguments()
    {
        var lines = LaunchPlanBuilder.BuildAutoexec(SampleGame(), LaunchMode.Setup, EngineKind.Staging);
        Assert.Contains("SETUP.EXE", lines);
        Assert.DoesNotContain(lines, l => l.Contains("-warp"));
    }

    [Fact]
    public void BatchFilesAreCalledSoDosBoxStillExits()
    {
        var game = SampleGame();
        game.Executable = "PLAY.BAT";
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Play, EngineKind.Staging);
        Assert.Contains("call PLAY.BAT -warp 1 1", lines);
        Assert.Equal("exit", lines[^1]);
    }

    [Fact]
    public void LongFolderNamesAreMountedDirectly()
    {
        var game = SampleGame();
        game.Executable = @"Monkey Island\MONKEY.EXE";
        var warnings = new List<string>();
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Play, EngineKind.Staging, warnings);
        Assert.Contains("mount c \"" + Path.Combine(@"C:\Games\Doom", @"Monkey Island") + "\"", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("cd "));
        Assert.Single(warnings);
    }

    [Fact]
    public void MountsCdImagesAndFloppiesWhenPlaying()
    {
        var game = SampleGame();
        game.CdImages.AddRange(new[] { @"D:\Isos\disc1.cue", @"D:\Isos\disc2.cue" });
        game.FloppyImages.Add(@"D:\Floppies\boot.img");
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Play, EngineKind.Staging);
        Assert.Contains("mount d \"D:\\Isos\\disc1.cue\" \"D:\\Isos\\disc2.cue\" -t iso", lines);
        Assert.Contains("mount a \"D:\\Floppies\\boot.img\" -t floppy", lines);

        var legacy = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Play, EngineKind.DosBoxX);
        Assert.Contains("imgmount d \"D:\\Isos\\disc1.cue\" \"D:\\Isos\\disc2.cue\" -t iso", legacy);
    }

    [Fact]
    public void ProgramOnCdRunsFromDriveD()
    {
        var game = new Game { GameFolder = @"C:\Saves\X", Executable = @"D:\BIN\GAME.EXE" };
        game.CdImages.Add(@"C:\x.iso");
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Play, EngineKind.Staging);
        Assert.Contains("D:", lines);
        Assert.Contains("cd \\BIN", lines);
        Assert.Contains("GAME.EXE", lines);
    }

    [Fact]
    public void InstallModeMountsMediaAndRunsInstaller()
    {
        var game = new Game
        {
            GameFolder = @"C:\Games\X-COM",
            Status = GameStatus.NeedsInstall,
            InstallMedia = InstallMediaKind.CdRom,
            InstallerExecutable = "INSTALL.EXE",
        };
        game.InstallImages.Add(@"E:\xcom.iso");
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Install, EngineKind.Staging);
        Assert.Equal(new[]
        {
            "@echo off",
            "mount c \"C:\\Games\\X-COM\"",
            "mount d \"E:\\xcom.iso\" -t iso",
            "D:",
            "INSTALL.EXE",
            "exit",
        }, lines);
    }

    [Fact]
    public void FloppyInstallUsesDriveA()
    {
        var game = new Game { GameFolder = @"C:\G", InstallMedia = InstallMediaKind.Floppy, InstallerExecutable = "INSTALL.EXE" };
        game.InstallImages.AddRange(new[] { @"C:\d1.img", @"C:\d2.img" });
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Install, EngineKind.Staging);
        Assert.Contains("mount a \"C:\\d1.img\" \"C:\\d2.img\" -t floppy", lines);
        Assert.Contains("A:", lines);
    }

    [Fact]
    public void PreLaunchCommandsRunBeforeTheGame()
    {
        var game = SampleGame();
        game.CustomSettings = new GameSettings { PreLaunchCommands = "loadfix\r\nSET BLASTER=A220 I7 D1" };
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Play, EngineKind.Staging, settings: game.CustomSettings);
        Assert.True(lines.IndexOf("loadfix") < lines.IndexOf("C:"));
        Assert.Contains("SET BLASTER=A220 I7 D1", lines);
    }

    [Fact]
    public void StagingConfigTargetsPrimaryDisplayAndQuietStartup()
    {
        using var tmp = new TempDir();
        var paths = new AppPaths(tmp.Path);
        var app = new AppSettings();
        app.DefaultGameSettings.CpuSpeed = CpuSpeedMode.Fixed;
        app.DefaultGameSettings.FixedCycles = 8000;
        app.DefaultGameSettings.ExtraConfig = "[render]\nshader = sharp\n[autoexec]\nrem extra";

        var plan = LaunchPlanBuilder.Build(SampleGame(), app, paths, @"C:\engine\dosbox.exe", EngineKind.Staging, LaunchMode.Play);
        var values = IniDocument.Parse(plan.ConfigText, out var autoexec);
        string Get(string s, string k) => values.Single(v => v.Section == s && v.Key == k).Value;

        Assert.Equal("0", Get("sdl", "display"));
        Assert.Equal("true", Get("sdl", "fullscreen"));
        Assert.Equal("quiet", Get("dosbox", "startup_verbosity"));
        Assert.Equal("8000", Get("cpu", "cpu_cycles"));
        Assert.Equal("sharp", Get("render", "shader")); // extra config overrides
        Assert.Equal("rem extra", autoexec[^1]);
        Assert.Equal(new[] { "--noprimaryconf", "--nolocalconf", "--conf", plan.ConfigPath }, plan.Arguments);
    }

    [Fact]
    public void DosBoxXAndClassicUseLegacyCycleSyntax()
    {
        using var tmp = new TempDir();
        var paths = new AppPaths(tmp.Path);
        var app = new AppSettings();
        app.DefaultGameSettings.CpuSpeed = CpuSpeedMode.Fixed;
        app.DefaultGameSettings.FixedCycles = 3000;

        foreach (var kind in new[] { EngineKind.DosBoxX, EngineKind.Classic })
        {
            var plan = LaunchPlanBuilder.Build(SampleGame(), app, paths, @"C:\x\dosbox.exe", kind, LaunchMode.Play);
            var values = IniDocument.Parse(plan.ConfigText, out _);
            Assert.Equal("fixed 3000", values.Single(v => v.Section == "cpu" && v.Key == "cycles").Value);
            Assert.Contains("-conf", plan.Arguments);
        }
    }

    [Fact]
    public void ImportsGogReleaseWithAbsolutePaths()
    {
        using var tmp = new TempDir();
        var root = tmp.Dir("Tyrian 2000");
        tmp.Dir("Tyrian 2000/DOSBOX");
        tmp.File("Tyrian 2000/game.ins", text: "FILE \"game.gog\" BINARY");
        tmp.File("Tyrian 2000/goggame-1207658932.info", text: """
            {
              "name": "Tyrian 2000",
              "playTasks": [
                {
                  "isPrimary": true,
                  "arguments": "-conf \"..\\dosboxTyrian2000.conf\" -conf \"..\\dosboxTyrian2000_single.conf\" -noconsole -c \"exit\"",
                  "workingDir": "DOSBOX"
                }
              ]
            }
            """);
        tmp.File("Tyrian 2000/dosboxTyrian2000.conf", text: "[cpu]\ncycles=fixed 12000\n[dosbox]\nmemsize=32\n");
        tmp.File("Tyrian 2000/dosboxTyrian2000_single.conf", text: "[autoexec]\n@echo off\nmount C \"..\"\nimgmount d \"..\\game.ins\" -t iso -fs iso\nc:\ncd TYRIAN\ntyrian.exe\nexit\n");

        var imported = DosBoxConfImporter.TryImportGog(root);
        Assert.NotNull(imported);
        Assert.Equal("Tyrian 2000", imported!.Title);
        Assert.Contains($"mount C \"{Path.GetFullPath(root)}\"", imported.Autoexec);
        Assert.Contains($"imgmount d \"{Path.Combine(Path.GetFullPath(root), "game.ins")}\" -t iso -fs iso", imported.Autoexec);
        Assert.Equal(CpuSpeedMode.Fixed, imported.Settings.CpuSpeed);
        Assert.Equal(12000, imported.Settings.FixedCycles);
        Assert.Equal(32, imported.Settings.MemoryMb);

        var game = new Game { GameFolder = root, CustomAutoexec = imported.Autoexec };
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Play, EngineKind.Staging);
        Assert.Equal("tyrian.exe", lines[^2]);
        Assert.Equal("exit", lines[^1]);
        Assert.Single(lines, l => l == "@echo off");
    }

    [Fact]
    public void LibraryRoundTrips()
    {
        using var tmp = new TempDir();
        var store = new LibraryStore(new AppPaths(tmp.Path));
        var game = SampleGame();
        game.CdImages.Add("x.iso");
        game.CustomSettings = new GameSettings { Shader = "sharp", CpuSpeed = CpuSpeedMode.Max };
        store.SaveGames(new[] { game });
        store.SaveSettings(new AppSettings { GameDisplayIndex = 0, Theme = AppTheme.Light });

        var loaded = store.LoadGames().Single();
        Assert.Equal(game.Id, loaded.Id);
        Assert.Equal("sharp", loaded.CustomSettings!.Shader);
        Assert.Equal(CpuSpeedMode.Max, loaded.CustomSettings.CpuSpeed);
        Assert.Equal("x.iso", loaded.CdImages.Single());
        Assert.Equal(AppTheme.Light, store.LoadSettings().Theme);
    }

    [Fact]
    public void PicksWindowsX64ReleaseAsset()
    {
        const string json = """
            {
              "tag_name": "v0.83.1",
              "assets": [
                { "name": "dosbox-staging-linux-x86_64-v0.83.1.tar.xz", "browser_download_url": "https://x/linux" },
                { "name": "dosbox-staging-windows-arm64-v0.83.1.zip", "browser_download_url": "https://x/arm" },
                { "name": "dosbox-staging-windows-x64-v0.83.1.zip", "browser_download_url": "https://x/win" },
                { "name": "dosbox-staging-windows-x64-v0.83.1-setup.exe", "browser_download_url": "https://x/setup" }
              ]
            }
            """;
        var asset = ReleaseAssetPicker.PickWindowsZip(json);
        Assert.Equal("https://x/win", asset!.Url);
        Assert.Equal("v0.83.1", asset.Version);
        Assert.Equal("https://x/arm", ReleaseAssetPicker.PickWindowsZip(json, arm64: true)!.Url);
    }

    [Fact]
    public void DetectsEngineKind()
    {
        Assert.Equal(EngineKind.DosBoxX, EngineLocator.DetectKind(@"C:\Tools\dosbox-x.exe"));
        Assert.Equal(EngineKind.Staging, EngineLocator.DetectKind("C:/Program Files/DOSBox Staging/dosbox.exe"));
        Assert.Equal(EngineKind.Staging, EngineLocator.DetectKind(@"C:\x\dosbox.exe", "DOSBox Staging"));
    }

    [Fact]
    public void UnattendedInstallTypesEnterIntoTheInstaller()
    {
        var game = new Game { GameFolder = @"C:\G", InstallMedia = InstallMediaKind.CdRom, InstallerExecutable = @"SETUP\INSTALL.EXE" };
        game.InstallImages.Add(@"E:\x.iso");
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Install, EngineKind.Staging, unattended: true);
        var autotype = lines.Single(l => l.StartsWith("autotype ", StringComparison.Ordinal));
        Assert.StartsWith("autotype -w 6 -p 2.5 enter enter", autotype);
        Assert.Equal(LaunchPlanBuilder.UnattendedKeyCount, autotype.Split(' ').Count(w => w == "enter"));
        Assert.Equal(lines.IndexOf("INSTALL.EXE") - 1, lines.IndexOf(autotype));
        Assert.Equal("exit", lines[^1]);

        // Engines without AUTOTYPE run the installer normally; a plain install never types.
        Assert.DoesNotContain(LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Install, EngineKind.DosBoxX, unattended: true), l => l.StartsWith("autotype", StringComparison.Ordinal));
        Assert.DoesNotContain(LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Install, EngineKind.Staging), l => l.StartsWith("autotype", StringComparison.Ordinal));
    }

    [Fact]
    public void InstallerBelowALongFolderNameIsMountedDirectly()
    {
        var game = new Game
        {
            GameFolder = @"C:\Games\Duke",
            InstallSourceFolder = @"Z:\PC Games\Duke Nukem 3D",
            InstallMedia = InstallMediaKind.CdRom,
            InstallerExecutable = @"Setup Files\INSTALL.EXE",
        };
        var lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Install, EngineKind.Staging);
        Assert.Contains($"mount d \"{Path.Combine(@"Z:\PC Games\Duke Nukem 3D", "Setup Files")}\" -t cdrom", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("cd ", StringComparison.Ordinal));
        Assert.Contains("INSTALL.EXE", lines);

        // An 8.3 folder is still reached with CD.
        game.InstallerExecutable = @"DUKE3D\INSTALL.EXE";
        lines = LaunchPlanBuilder.BuildAutoexec(game, LaunchMode.Install, EngineKind.Staging);
        Assert.Contains("mount d \"Z:\\PC Games\\Duke Nukem 3D\" -t cdrom", lines);
        Assert.Contains("cd \\DUKE3D", lines);
    }
}
