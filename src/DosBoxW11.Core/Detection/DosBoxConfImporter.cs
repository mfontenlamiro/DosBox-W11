using System.Text;
using System.Text.Json;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Detection;

/// <summary>Result of importing an existing DOSBox setup (a GOG.com game folder or a plain dosbox .conf).</summary>
public sealed class ImportedConfig
{
    public List<string> Autoexec { get; } = new();

    public GameSettings Settings { get; } = new();

    public bool HasSettings { get; set; }

    public string? Title { get; set; }
}

/// <summary>
/// Imports start-up commands and key settings from existing DOSBox configuration files, rewriting
/// relative mount paths into absolute ones so the game no longer depends on its original working folder.
/// Supports the layout used by GOG.com DOS releases (goggame-*.info + dosbox*.conf).
/// </summary>
public static class DosBoxConfImporter
{
    /// <summary>Detects a GOG.com DOSBox release and imports it, or returns null if the folder is not one.</summary>
    public static ImportedConfig? TryImportGog(string gameFolder)
    {
        string? infoFile;
        try
        {
            infoFile = Directory.EnumerateFiles(gameFolder, "goggame-*.info").FirstOrDefault();
        }
        catch (IOException)
        {
            return null;
        }

        if (infoFile is null)
        {
            return TryImportLooseConf(gameFolder);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(infoFile));
            var root = doc.RootElement;
            var title = root.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (!root.TryGetProperty("playTasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array)
            {
                return TryImportLooseConf(gameFolder);
            }

            JsonElement? chosen = null;
            foreach (var task in tasks.EnumerateArray())
            {
                if (task.TryGetProperty("isPrimary", out var p) && p.ValueKind == JsonValueKind.True)
                {
                    chosen = task;
                    break;
                }

                chosen ??= task;
            }

            if (chosen is null)
            {
                return TryImportLooseConf(gameFolder);
            }

            var args = chosen.Value.TryGetProperty("arguments", out var a) ? a.GetString() ?? string.Empty : string.Empty;
            var workingDir = chosen.Value.TryGetProperty("workingDir", out var w) ? w.GetString() ?? string.Empty : string.Empty;
            var baseDir = Path.GetFullPath(Path.Combine(gameFolder, workingDir.Replace('\\', Path.DirectorySeparatorChar)));

            var confs = ExtractConfArguments(args)
                .Select(c => Path.GetFullPath(Path.Combine(baseDir, c.Replace('\\', Path.DirectorySeparatorChar))))
                .Where(File.Exists)
                .ToList();
            if (confs.Count == 0)
            {
                return TryImportLooseConf(gameFolder);
            }

            var result = Import(confs, baseDir);
            result.Title = title;
            return result.Autoexec.Count > 0 ? result : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return TryImportLooseConf(gameFolder);
        }
    }

    /// <summary>Imports a folder that ships its own dosbox*.conf with mount commands in [autoexec].</summary>
    public static ImportedConfig? TryImportLooseConf(string gameFolder)
    {
        List<string> confs;
        try
        {
            confs = Directory.EnumerateFiles(gameFolder, "*.conf", SearchOption.TopDirectoryOnly)
                .Where(f => Path.GetFileName(f).Contains("dosbox", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Length)
                .ToList();
        }
        catch (IOException)
        {
            return null;
        }

        // Use the configuration files that actually mount something.
        var withMounts = confs.Where(c => ReadAutoexec(c).Any(IsMountLine)).ToList();
        if (withMounts.Count == 0)
        {
            return null;
        }

        var settingsOnly = confs.Except(withMounts).ToList();
        var ordered = settingsOnly.Concat(withMounts.Take(1)).ToList();
        var result = Import(ordered, gameFolder);
        return result.Autoexec.Count > 0 ? result : null;
    }

    /// <summary>Imports one or more configuration files whose relative paths are relative to <paramref name="baseDir"/>.</summary>
    public static ImportedConfig Import(IEnumerable<string> confFiles, string baseDir)
    {
        var result = new ImportedConfig();
        foreach (var conf in confFiles)
        {
            var text = File.ReadAllText(conf);
            var values = IniDocument.Parse(text, out var autoexec);
            ApplySettings(values, result);
            foreach (var line in autoexec)
            {
                var rewritten = RewriteLine(line, baseDir, Path.GetDirectoryName(conf) ?? baseDir);
                if (rewritten is not null)
                {
                    result.Autoexec.Add(rewritten);
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> ReadAutoexec(string conf)
    {
        try
        {
            IniDocument.Parse(File.ReadAllText(conf), out var autoexec);
            return autoexec;
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    private static bool IsMountLine(string line)
    {
        var first = Tokenize(line.Trim().TrimStart('@')).FirstOrDefault() ?? string.Empty;
        return first.Equals("mount", StringComparison.OrdinalIgnoreCase) || first.Equals("imgmount", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Extracts the values of <c>-conf</c> / <c>--conf</c> arguments from a command line.</summary>
    public static List<string> ExtractConfArguments(string args)
    {
        var tokens = Tokenize(args);
        var result = new List<string>();
        for (var i = 0; i < tokens.Count - 1; i++)
        {
            if (tokens[i].Equals("-conf", StringComparison.OrdinalIgnoreCase) || tokens[i].Equals("--conf", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(tokens[++i]);
            }
        }

        return result;
    }

    /// <summary>Rewrites relative host paths in mount / imgmount lines. Returns null for lines that should be dropped.</summary>
    internal static string? RewriteLine(string line, string baseDir, string confDir)
    {
        var trimmed = line.Trim();
        var tokens = Tokenize(trimmed.TrimStart('@'));
        if (tokens.Count == 0)
        {
            return line;
        }

        var cmd = tokens[0].ToLowerInvariant();
        if (cmd is not ("mount" or "imgmount"))
        {
            return line;
        }

        if (tokens.Count < 3 || tokens[1].StartsWith('-'))
        {
            return line; // "mount -u x" etc.
        }

        var sb = new StringBuilder();
        sb.Append(tokens[0]).Append(' ').Append(tokens[1]);
        var inPaths = true;
        for (var i = 2; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.StartsWith('-'))
            {
                inPaths = false;
            }

            if (inPaths && (cmd == "imgmount" || i == 2))
            {
                sb.Append(' ').Append(DosPath.Quote(ResolveHostPath(t, baseDir, confDir)));
            }
            else
            {
                sb.Append(' ').Append(t.Contains(' ') ? DosPath.Quote(t) : t);
            }
        }

        return sb.ToString();
    }

    private static string ResolveHostPath(string path, string baseDir, string confDir)
    {
        var normalized = path.Replace('\\', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized) && !normalized.StartsWith(Path.DirectorySeparatorChar))
        {
            return path;
        }

        foreach (var dir in new[] { baseDir, confDir, Path.Combine(confDir, "DOSBOX") })
        {
            var full = Path.GetFullPath(Path.Combine(dir, normalized.TrimStart(Path.DirectorySeparatorChar)));
            if (Directory.Exists(full) || File.Exists(full))
            {
                return full;
            }
        }

        return Path.GetFullPath(Path.Combine(baseDir, normalized.TrimStart(Path.DirectorySeparatorChar)));
    }

    private static void ApplySettings(List<(string Section, string Key, string Value)> values, ImportedConfig result)
    {
        var s = result.Settings;
        foreach (var (section, key, value) in values)
        {
            var v = value.Trim().ToLowerInvariant();
            switch (key.ToLowerInvariant())
            {
                case "machine":
                    s.Machine = v switch
                    {
                        "svga_s3" or "svga_et3000" or "svga_et4000" or "svga_paradise" or "vesa_nolfb" or "ega" or "cga"
                            or "tandy" or "pcjr" or "hercules" or "cga_mono" => v,
                        "vgaonly" => "svga_paradise",
                        "vesa_oldvbe" => "vesa_nolfb",
                        _ => s.Machine,
                    };
                    result.HasSettings = true;
                    break;
                case "memsize" when int.TryParse(v, out var mem):
                    s.MemoryMb = Math.Clamp(mem, 1, 256);
                    result.HasSettings = true;
                    break;
                case "cycles" or "cpu_cycles":
                    ApplyCycles(v, s);
                    result.HasSettings = true;
                    break;
                case "core" when section == "cpu":
                    s.CpuCore = v is "auto" or "dynamic" or "normal" or "simple" ? v : "auto";
                    result.HasSettings = true;
                    break;
                case "sbtype":
                    s.SoundBlaster = v switch
                    {
                        "sb1" or "sb2" or "sbpro1" or "sbpro2" or "sb16" or "gb" or "none" or "ess" => v,
                        _ => s.SoundBlaster,
                    };
                    result.HasSettings = true;
                    break;
                case "gus":
                    s.GravisUltrasound = v is "true" or "on" or "1" or "yes";
                    result.HasSettings = true;
                    break;
                case "mididevice":
                    s.MidiDevice = v switch
                    {
                        "mt32" => "mt32",
                        "fluidsynth" => "fluidsynth",
                        "none" => "none",
                        _ => "auto",
                    };
                    result.HasSettings = true;
                    break;
            }
        }
    }

    private static void ApplyCycles(string v, GameSettings s)
    {
        // Accepts: auto, max, 12000, fixed 12000, auto 3000 limit 50000, max 90%
        var parts = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return;
        }

        if (parts[0] == "max")
        {
            s.CpuSpeed = CpuSpeedMode.Max;
        }
        else if (parts[0] == "auto")
        {
            s.CpuSpeed = CpuSpeedMode.Auto;
        }
        else
        {
            var numberText = parts[0] == "fixed" && parts.Length > 1 ? parts[1] : parts[0];
            if (int.TryParse(numberText, out var cycles) && cycles > 0)
            {
                s.CpuSpeed = CpuSpeedMode.Fixed;
                s.FixedCycles = cycles;
            }
        }
    }

    /// <summary>Splits a command line into tokens, honouring double quotes.</summary>
    public static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        foreach (var c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
                continue;
            }

            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                    hasToken = false;
                }

                continue;
            }

            sb.Append(c);
            hasToken = true;
        }

        if (hasToken)
        {
            tokens.Add(sb.ToString());
        }

        return tokens;
    }
}
