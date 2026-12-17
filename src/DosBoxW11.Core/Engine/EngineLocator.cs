using System.Text.Json;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Engine;

/// <summary>Finds an installed DOSBox engine and works out which flavour it is.</summary>
public static class EngineLocator
{
    /// <summary>Executable names recognised as engines, best first.</summary>
    public static readonly string[] ExecutableNames = { "dosbox.exe", "dosbox-x.exe", "DOSBox.exe" };

    /// <summary>Guesses the engine flavour from the executable path and its folder contents.</summary>
    public static EngineKind DetectKind(string enginePath, string? productName = null)
    {
        if (!string.IsNullOrEmpty(productName))
        {
            if (productName.Contains("Staging", StringComparison.OrdinalIgnoreCase))
            {
                return EngineKind.Staging;
            }

            if (productName.Contains("DOSBox-X", StringComparison.OrdinalIgnoreCase))
            {
                return EngineKind.DosBoxX;
            }
        }

        var file = Path.GetFileName(enginePath);
        if (file.Contains("dosbox-x", StringComparison.OrdinalIgnoreCase))
        {
            return EngineKind.DosBoxX;
        }

        var dir = Path.GetDirectoryName(enginePath) ?? string.Empty;
        if (dir.Contains("staging", StringComparison.OrdinalIgnoreCase)
            || File.Exists(Path.Combine(dir, "dosbox_with_debugger.exe"))
            || Directory.Exists(Path.Combine(dir, "resources", "shaders")))
        {
            return EngineKind.Staging;
        }

        if (dir.Contains("dosbox-x", StringComparison.OrdinalIgnoreCase))
        {
            return EngineKind.DosBoxX;
        }

        return EngineKind.Classic;
    }

    /// <summary>Folders searched for an engine when none is configured, in priority order.</summary>
    public static IEnumerable<string> CandidateFolders(string appDirectory, string dataEngineDir)
    {
        yield return Path.Combine(appDirectory, "engine");
        yield return dataEngineDir;

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localPrograms = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

        foreach (var root in new[] { programFiles, localPrograms, programFilesX86 })
        {
            if (string.IsNullOrEmpty(root))
            {
                continue;
            }

            yield return Path.Combine(root, "DOSBox Staging");
            yield return Path.Combine(root, "DOSBox-Staging");
            yield return Path.Combine(root, "DOSBox-X");
            yield return Path.Combine(root, "DOSBox-0.74-3");
            yield return Path.Combine(root, "DOSBox-0.74");
        }

        yield return @"C:\DOSBox-X";
    }

    /// <summary>Returns the first engine executable found in the candidate folders (searching two levels deep).</summary>
    public static string? FindInstalled(IEnumerable<string> folders)
    {
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var found = FindInFolder(folder, 2);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    public static string? FindInFolder(string folder, int depth)
    {
        foreach (var name in ExecutableNames)
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        if (depth <= 0)
        {
            return null;
        }

        try
        {
            foreach (var sub in Directory.EnumerateDirectories(folder).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var found = FindInFolder(sub, depth - 1);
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

/// <summary>Picks the Windows download from a GitHub "latest release" API response.</summary>
public static class ReleaseAssetPicker
{
    public const string StagingLatestReleaseApi = "https://api.github.com/repos/dosbox-staging/dosbox-staging/releases/latest";

    /// <summary>Known-good fallback used when the GitHub API cannot be reached.</summary>
    public const string StagingFallbackVersion = "v0.83.1";

    public const string StagingFallbackUrl =
        "https://github.com/dosbox-staging/dosbox-staging/releases/download/v0.83.1/dosbox-staging-windows-x64-v0.83.1.zip";

    public sealed record Asset(string Version, string Name, string Url);

    public static Asset? PickWindowsZip(string releaseJson, bool arm64 = false)
    {
        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;
        var version = root.TryGetProperty("tag_name", out var tag) ? tag.GetString() ?? "unknown" : "unknown";
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var wantedArch = arm64 ? "arm64" : "x64";
        Asset? fallback = null;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                || !name.Contains("windows", StringComparison.OrdinalIgnoreCase)
                || name.Contains("debug", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.Contains(wantedArch, StringComparison.OrdinalIgnoreCase))
            {
                return new Asset(version, name, url);
            }

            if (!name.Contains("arm64", StringComparison.OrdinalIgnoreCase))
            {
                fallback ??= new Asset(version, name, url);
            }
        }

        return fallback;
    }
}
