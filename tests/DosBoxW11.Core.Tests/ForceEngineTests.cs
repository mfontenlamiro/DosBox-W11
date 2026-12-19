using System.IO.Compression;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Tests;

public class ForceEngineTests
{
    private static readonly byte[] GobHeader = { (byte)'G', (byte)'O', (byte)'B', 0x0A, 8, 0, 0, 0, 0, 0, 0, 0 };

    private static string DarkForces(TempDir dir, string sub = "DARK")
    {
        foreach (var f in ForceEngine.RequiredFiles)
        {
            dir.File(Path.Combine(sub, f));
        }

        dir.Dir(Path.Combine(sub, "LFD"));
        return Path.Combine(dir.Path, sub);
    }

    [Fact]
    public void FindsTheDataFolderInsideTheGameFolder()
    {
        using var dir = new TempDir();
        var data = DarkForces(dir, Path.Combine("GAMES", "DARK"));
        var game = new Game { GameFolder = dir.Path };
        Assert.Equal(data, ForceEngine.FindDataFolder(game));
        Assert.Empty(ForceEngine.MissingFiles(data));
    }

    [Fact]
    public void OtherGamesAreNotDarkForces()
    {
        using var dir = new TempDir();
        dir.File(@"DOOM\DOOM.EXE");
        Assert.Null(ForceEngine.FindDataFolder(new Game { GameFolder = dir.Path }));
    }

    [Fact]
    public void ReportsMissingGameFiles()
    {
        using var dir = new TempDir();
        dir.File(@"DARK\dark.gob");
        dir.File(@"DARK\textures.gob");
        var missing = ForceEngine.MissingFiles(Path.Combine(dir.Path, "DARK"));
        Assert.Equal(new[] { "SOUNDS.GOB", "SPRITES.GOB", "LFD folder" }, missing);
    }

    [Fact]
    public void ArgumentsStartDarkForcesAndUseTheHdModWhenInstalled()
    {
        using var dir = new TempDir();
        var data = DarkForces(dir);
        Assert.Equal(new[] { "-gDARK" }, ForceEngine.BuildArguments(data));

        dir.File(@"DARK\Mods\DarkForcesHD\DFHD.GOB");
        Assert.Equal(new[] { "-gDARK", "-uDarkForcesHD/DFHD.GOB" }, ForceEngine.BuildArguments(data));
    }

    [Fact]
    public void SettingsPointAtTheGameAndKeepOtherLines()
    {
        var existing = "[Window]\r\nx=10\r\nfullscreen=false\r\n\r\n[Graphics]\r\ngameWidth=1920\r\nvsync=true\r\n\r\n[Dark_Forces]\r\nsourcePath=\"C:\\Old\\\"\r\nemulatorPath=\"\"\r\n";
        var text = ForceEngine.ConfigureSettings(existing, Path.Combine("C:", "Games", "DARK"), applyHdDefaults: true);
        var values = Util.IniDocument.Parse(text, out _);
        string? Get(string s, string k) => values.LastOrDefault(v => v.Section == s.ToLowerInvariant() && v.Key == k).Value;

        Assert.EndsWith("DARK" + Path.DirectorySeparatorChar + "\"", Get("Dark_Forces", "sourcePath"));
        Assert.Equal("\"\"", Get("Dark_Forces", "emulatorPath"));
        Assert.Equal("10", Get("Window", "x"));
        Assert.Equal("true", Get("Window", "fullscreen"));
        Assert.Equal("3840", Get("Graphics", "gameWidth"));
        Assert.Equal("true", Get("Graphics", "vsync"));
        Assert.Equal("2", Get("Graphics", "colorMode"));
        Assert.Equal("1", Get("Enhancements", "hdTextures"));
        Assert.Single(values, v => v.Key == "gameWidth");
    }

    [Fact]
    public void SettingsWithoutDefaultsOnlyChangeTheGamePath()
    {
        var existing = "[Graphics]\r\ngameWidth=1920\r\n";
        var text = ForceEngine.ConfigureSettings(existing, @"D:\DF", applyHdDefaults: false);
        Assert.Contains("gameWidth=1920", text);
        Assert.Contains("[Dark_Forces]", text);
        Assert.DoesNotContain("hdTextures", text);
    }

    [Fact]
    public void NewKeysGoAtTheEndOfTheirSection()
    {
        var text = ForceEngine.SetIniValues("[A]\r\nx=1\r\n\r\n[B]\r\ny=2\r\n", new[] { ("A", "z", "3") });
        Assert.Equal("[A]\r\nx=1\r\nz=3\r\n\r\n[B]\r\ny=2\r\n", text);
    }

    [Fact]
    public void PicksTheWindowsZipFromARelease()
    {
        const string json = """
            {"tag_name":"v1.30.000","assets":[
              {"name":"TheForceEngine-1.30.000-src.zip","browser_download_url":"https://x/src.zip"},
              {"name":"TheForceEngine-linux-x86_64.AppImage","browser_download_url":"https://x/app"},
              {"name":"TheForceEngine-macos.zip","browser_download_url":"https://x/mac.zip"},
              {"name":"TheForceEngine_v1.30.000.zip","browser_download_url":"https://x/win.zip"}]}
            """;
        var asset = ForceEngine.PickWindowsZip(json);
        Assert.NotNull(asset);
        Assert.Equal("https://x/win.zip", asset!.Url);
        Assert.Equal("v1.30.000", asset.Version);
    }

    [Fact]
    public void InstallsTheHdPackFromItsZip()
    {
        using var dir = new TempDir();
        var data = DarkForces(dir);
        var zipPath = Path.Combine(dir.Path, "DarkForcesHD-pack.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            Write(zip, "enhanced.gob", GobHeader);
            Write(zip, "Mods/DarkForcesHD/DFHD.GOB", GobHeader);
            Write(zip, "Mods/DarkForcesHD/DFHD.txt", new byte[] { 65 });
            Write(zip, "LEEME-DarkForcesHD.md", new byte[] { 65 });
        }

        ForceEngine.InstallHdPack(zipPath, data);
        Assert.True(ForceEngine.HasHdPack(data));
        Assert.True(ForceEngine.HasHdMod(data));
        Assert.False(File.Exists(Path.Combine(data, "LEEME-DarkForcesHD.md")));

        ForceEngine.RemoveHdPack(data);
        Assert.False(ForceEngine.HasHdPack(data));
        Assert.False(Directory.Exists(Path.Combine(data, "Mods")));
        Assert.Empty(ForceEngine.MissingFiles(data));
    }

    [Fact]
    public void RejectsZipsThatAreNotTheHdPack()
    {
        using var dir = new TempDir();
        var data = DarkForces(dir);
        var zipPath = Path.Combine(dir.Path, "other.zip");
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            Write(zip, "enhanced.gob", new byte[] { 1, 2, 3, 4 });
        }

        Assert.Throws<InvalidDataException>(() => ForceEngine.InstallHdPack(zipPath, data));
        Assert.False(ForceEngine.HasHdPack(data));
    }

    [Fact]
    public void SettingsFileIsNextToTheProgramInAPortableInstall()
    {
        using var dir = new TempDir();
        var exe = dir.File(@"tfe\TheForceEngine.exe");
        var docs = dir.Dir("Documents");
        Assert.Equal(Path.Combine(docs, "TheForceEngine", "settings.ini"), ForceEngine.SettingsFileFor(exe, docs, portable: false));
        Assert.Equal(Path.Combine(dir.Path, "tfe", "settings.ini"), ForceEngine.SettingsFileFor(exe, docs, portable: true));

        dir.File(@"tfe\settings.ini");
        Assert.Equal(Path.Combine(dir.Path, "tfe", "settings.ini"), ForceEngine.SettingsFileFor(exe, docs, portable: false));
    }

    private static void Write(ZipArchive zip, string name, byte[] data)
    {
        using var s = zip.CreateEntry(name).Open();
        s.Write(data);
    }
}
