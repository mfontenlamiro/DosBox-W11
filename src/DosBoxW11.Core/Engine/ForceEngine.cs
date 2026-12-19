using System.IO.Compression;
using System.Text.Json;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Engine;

/// <summary>
/// Support for The Force Engine (TFE), the open-source re-implementation of the Jedi engine that plays
/// STAR WARS: Dark Forces natively at any resolution (4K, widescreen, GPU renderer, true colour) with the
/// original game data and the original game logic. DOSBox can only enlarge the game's 320x200 picture.
/// </summary>
public static class ForceEngine
{
    public const string ExeName = "TheForceEngine.exe";

    /// <summary>The game data TFE needs, all in one folder.</summary>
    public static readonly string[] RequiredFiles = { "DARK.GOB", "SOUNDS.GOB", "TEXTURES.GOB", "SPRITES.GOB" };

    /// <summary>HD textures and sprites; TFE loads this file from the game data folder by itself.</summary>
    public const string HdPackFile = "enhanced.gob";

    /// <summary>The HD pack's mod (per-level colour fixes), relative to the game data folder's <c>Mods</c> folder.</summary>
    public const string HdModGob = "DarkForcesHD/DFHD.GOB";

    public const string LatestReleaseApi = "https://api.github.com/repos/luciusDXL/TheForceEngine/releases/latest";

    public const string DownloadsPage = "https://theforceengine.github.io/downloads.html";

    /// <summary>The folder holding DARK.GOB, searched in the game folder and its CD folder, or null.</summary>
    public static string? FindDataFolder(Game game)
    {
        foreach (var root in new[] { game.GameFolder, game.CdFolder })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            var found = FindFolderWith(root, "DARK.GOB", depth: 3);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Required game files missing from <paramref name="dataFolder"/> (TFE needs every GOB and the LFD folder).</summary>
    public static IReadOnlyList<string> MissingFiles(string dataFolder)
    {
        var missing = RequiredFiles.Where(f => FindEntry(dataFolder, f, directory: false) is null).ToList();
        if (FindEntry(dataFolder, "LFD", directory: true) is null)
        {
            missing.Add("LFD folder");
        }

        return missing;
    }

    public static bool HasHdPack(string dataFolder) => FindEntry(dataFolder, HdPackFile, directory: false) is not null;

    public static bool HasHdMod(string dataFolder) => File.Exists(ModGobPath(dataFolder));

    private static string ModGobPath(string dataFolder) =>
        Path.Combine(dataFolder, "Mods", HdModGob.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Command line: start Dark Forces straight away (no TFE title screen), through the HD pack's mod
    /// when it is installed so its per-level colour fixes apply. TFE looks for mods in the game data
    /// folder's <c>Mods</c> folder.
    /// </summary>
    public static List<string> BuildArguments(string dataFolder)
    {
        var args = new List<string> { "-gDARK" };
        if (HasHdMod(dataFolder))
        {
            args.Add("-u" + HdModGob);
        }

        return args;
    }

    /// <summary>
    /// The settings.ini a TFE program uses: the one next to it in a portable install (which is how the
    /// launcher installs TFE), otherwise the one in Documents\TheForceEngine.
    /// </summary>
    public static string SettingsFileFor(string exePath, string? documentsFolder, bool portable)
    {
        var local = Path.Combine(Path.GetDirectoryName(exePath)!, "settings.ini");
        if (portable || File.Exists(local) || string.IsNullOrWhiteSpace(documentsFolder))
        {
            return local;
        }

        return Path.Combine(documentsFolder, "TheForceEngine", "settings.ini");
    }

    /// <summary>
    /// Settings for 4K with the HD pack: 3840x2160 widescreen, GPU renderer in true colour (needed for HD
    /// assets), filtering, mipmaps, anisotropic filtering, bloom, a sky that does not stretch, HD textures
    /// and sprites. HUD and cutscenes stay original (HD versions need the Remaster's files).
    /// </summary>
    public static readonly (string Section, string Key, string Value)[] HdDefaults =
    {
        ("Window", "fullscreen", "true"),
        ("Graphics", "gameWidth", "3840"),
        ("Graphics", "gameHeight", "2160"),
        ("Graphics", "widescreen", "true"),
        ("Graphics", "renderer", "1"),
        ("Graphics", "colorMode", "2"),
        ("Graphics", "useBilinear", "true"),
        ("Graphics", "useMipmapping", "true"),
        ("Graphics", "bilinearSharpness", "0.750"),
        ("Graphics", "anisotropyQuality", "1.000"),
        ("Graphics", "bloomEnabled", "true"),
        ("Graphics", "skyMode", "1"),
        ("Enhancements", "hdTextures", "1"),
        ("Enhancements", "hdSprites", "1"),
    };

    /// <summary>
    /// Updates TFE's settings.ini text: points Dark Forces at <paramref name="dataFolder"/> and, when
    /// <paramref name="applyHdDefaults"/> is set, applies <see cref="HdDefaults"/>. Every other line is
    /// kept as it is.
    /// </summary>
    public static string ConfigureSettings(string? existing, string dataFolder, bool applyHdDefaults)
    {
        var path = dataFolder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        var values = new List<(string Section, string Key, string Value)>
        {
            ("Dark_Forces", "sourcePath", "\"" + path + "\""),
        };
        if (applyHdDefaults)
        {
            values.AddRange(HdDefaults);
        }

        return SetIniValues(existing ?? string.Empty, values);
    }

    /// <summary>Sets keys in INI text in place, adding missing keys at the end of their section (or a new section).</summary>
    internal static string SetIniValues(string text, IEnumerable<(string Section, string Key, string Value)> values)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        foreach (var (section, key, value) in values)
        {
            var line = key + "=" + value;
            var start = lines.FindIndex(l => IsSection(l, section));
            if (start < 0)
            {
                if (lines.Count > 0 && lines[^1].Trim().Length > 0)
                {
                    lines.Add(string.Empty);
                }

                lines.Add("[" + section + "]");
                lines.Add(line);
                continue;
            }

            var end = lines.FindIndex(start + 1, l => l.TrimStart().StartsWith('['));
            if (end < 0)
            {
                end = lines.Count;
            }

            var index = lines.FindIndex(start + 1, end - start - 1, l => KeyOf(l) is { } k && k.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                lines[index] = line;
            }
            else
            {
                // After the section's last non-blank line.
                var insert = end;
                while (insert > start + 1 && lines[insert - 1].Trim().Length == 0)
                {
                    insert--;
                }

                lines.Insert(insert, line);
            }
        }

        return string.Join("\r\n", lines) + "\r\n";
    }

    private static bool IsSection(string line, string section)
    {
        var t = line.Trim();
        return t.StartsWith('[') && t.EndsWith(']') && t[1..^1].Trim().Equals(section, StringComparison.OrdinalIgnoreCase);
    }

    private static string? KeyOf(string line)
    {
        var t = line.Trim();
        if (t.Length == 0 || t.StartsWith('#') || t.StartsWith(';') || t.StartsWith('['))
        {
            return null;
        }

        var eq = t.IndexOf('=');
        return eq > 0 ? t[..eq].Trim() : null;
    }

    /// <summary>Picks the Windows zip from a TFE GitHub release (the release also has Linux / macOS builds and sources).</summary>
    public static ReleaseAssetPicker.Asset? PickWindowsZip(string releaseJson)
    {
        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;
        var version = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() ?? "unknown" : "unknown";
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        string[] notWindows = { "linux", "ubuntu", "mac", "osx", "darwin", "appimage", "flatpak", "source", "src", "debug", "symbol", "pdb", "arm" };
        var candidates = new List<ReleaseAssetPicker.Asset>();
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                && url.Length > 0
                && !notWindows.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add(new ReleaseAssetPicker.Asset(version, name, url));
            }
        }

        return candidates.FirstOrDefault(a => a.Name.Contains("win", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault();
    }

    /// <summary>
    /// Installs the HD pack (DarkForcesHD-pack.zip, or an enhanced.gob with its Mods folder next to it)
    /// into the game data folder. Returns a short description of what was installed.
    /// </summary>
    public static string InstallHdPack(string source, string dataFolder)
    {
        if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return InstallFromZip(source, dataFolder);
        }

        if (!Path.GetFileName(source).Equals(HdPackFile, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Choose DarkForcesHD-pack.zip or its enhanced.gob.");
        }

        using (var head = File.OpenRead(source))
        {
            var magic = new byte[4];
            var read = head.ReadAtLeast(magic, 4, throwOnEndOfStream: false);
            CheckGob(magic.AsSpan(0, read), source);
        }

        File.Copy(source, Path.Combine(dataFolder, HdPackFile), overwrite: true);
        var modSource = Path.Combine(Path.GetDirectoryName(source)!, "Mods", "DarkForcesHD");
        if (Directory.Exists(modSource))
        {
            var target = Path.Combine(dataFolder, "Mods", "DarkForcesHD");
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(modSource))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
            }
        }

        return HasHdMod(dataFolder) ? "HD textures, HD sprites and per-level colour fixes" : "HD textures and HD sprites";
    }

    private static string InstallFromZip(string zipPath, string dataFolder)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var gob = zip.Entries.FirstOrDefault(e => e.Name.Equals(HdPackFile, StringComparison.OrdinalIgnoreCase))
                  ?? throw new InvalidDataException("This zip is not a Dark Forces HD pack: it has no enhanced.gob.");

        // Entries are taken relative to the folder holding enhanced.gob (the pack may sit in a sub-folder).
        var prefix = gob.FullName[..^gob.Name.Length];
        var root = Path.GetFullPath(dataFolder) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            if (entry.Name.Length == 0 || !entry.FullName.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var relative = entry.FullName[prefix.Length..].Replace('\\', '/');
            var isPack = relative.Equals(HdPackFile, StringComparison.OrdinalIgnoreCase);
            var isMod = relative.StartsWith("Mods/DarkForcesHD/", StringComparison.OrdinalIgnoreCase);
            if (!isPack && !isMod)
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The zip has an unsafe path: {entry.FullName}");
            }

            if (isPack)
            {
                using var head = entry.Open();
                var magic = new byte[4];
                var read = head.ReadAtLeast(magic, 4, throwOnEndOfStream: false);
                CheckGob(magic.AsSpan(0, read), entry.FullName);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }

        return HasHdMod(dataFolder) ? "HD textures, HD sprites and per-level colour fixes" : "HD textures and HD sprites";
    }

    private static void CheckGob(ReadOnlySpan<byte> magic, string name)
    {
        if (magic.Length < 4 || magic[0] != 'G' || magic[1] != 'O' || magic[2] != 'B' || magic[3] != 0x0A)
        {
            throw new InvalidDataException($"{name} is not a GOB file.");
        }
    }

    /// <summary>Removes the HD pack and its mod from the game data folder. The game's own files are not touched.</summary>
    public static void RemoveHdPack(string dataFolder)
    {
        if (FindEntry(dataFolder, HdPackFile, directory: false) is { } gob)
        {
            File.Delete(gob);
        }

        var mod = Path.Combine(dataFolder, "Mods", "DarkForcesHD");
        if (Directory.Exists(mod))
        {
            Directory.Delete(mod, recursive: true);
        }

        var mods = Path.Combine(dataFolder, "Mods");
        if (Directory.Exists(mods) && !Directory.EnumerateFileSystemEntries(mods).Any())
        {
            Directory.Delete(mods);
        }
    }

    /// <summary>Finds a file or folder by name, ignoring letter case (DOS games often use upper case).</summary>
    internal static string? FindEntry(string folder, string name, bool directory)
    {
        try
        {
            var entries = directory ? Directory.EnumerateDirectories(folder) : Directory.EnumerateFiles(folder);
            return entries.FirstOrDefault(e => Path.GetFileName(e).Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? FindFolderWith(string folder, string file, int depth)
    {
        if (FindEntry(folder, file, directory: false) is not null)
        {
            return folder;
        }

        if (depth == 0)
        {
            return null;
        }

        try
        {
            foreach (var sub in Directory.EnumerateDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(sub);
                if (name.Equals("Mods", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var found = FindFolderWith(sub, file, depth - 1);
                if (found is not null)
                {
                    return found;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }
}
