using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;

namespace DosBoxW11.App.Services;

/// <summary>Information about the engine that will run games.</summary>
public sealed record EngineInfo(string Path, EngineKind Kind, string Version)
{
    public string DisplayName => Kind switch
    {
        EngineKind.Staging => "DOSBox Staging",
        EngineKind.DosBoxX => "DOSBox-X",
        _ => "DOSBox",
    } + (string.IsNullOrWhiteSpace(Version) ? string.Empty : " " + Version);
}

/// <summary>Locates, identifies and downloads the DOSBox engine.</summary>
public sealed class EngineManager
{
    private readonly AppPaths _paths;
    private readonly string _appDirectory;

    public EngineManager(AppPaths paths, string appDirectory)
    {
        _paths = paths;
        _appDirectory = appDirectory;
    }

    /// <summary>Resolves the engine from the settings, falling back to auto-detection.</summary>
    public EngineInfo? Resolve(AppSettings settings)
    {
        var path = settings.EnginePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            path = EngineLocator.FindInstalled(EngineLocator.CandidateFolders(_appDirectory, _paths.EngineDir));
        }

        if (path is null)
        {
            return null;
        }

        string? product = null;
        var version = string.Empty;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            product = info.ProductName;
            version = info.FileMajorPart + info.FileMinorPart + info.FileBuildPart > 0
                ? $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}"
                : (info.ProductVersion ?? info.FileVersion ?? string.Empty).Split(' ', '+')[0].TrimEnd(',');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var kind = settings.EngineKindOverride ?? EngineLocator.DetectKind(path, product);
        return new EngineInfo(path, kind, version);
    }

    /// <summary>Folder of the launcher's own (portable) copy of The Force Engine.</summary>
    public string ForceEngineDir => Path.Combine(_paths.EngineDir, "tfe");

    /// <summary>The Force Engine program: the one chosen in Settings, else the launcher's own copy, or null.</summary>
    public string? ResolveForceEngine(AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.ForceEnginePath) && File.Exists(settings.ForceEnginePath))
        {
            return settings.ForceEnginePath;
        }

        return Directory.Exists(ForceEngineDir) ? FindFile(ForceEngineDir, ForceEngine.ExeName, 3) : null;
    }

    /// <summary>True for the launcher's own copy, which runs in portable mode (settings next to the program).</summary>
    public bool IsOwnForceEngine(string exe) =>
        Path.GetFullPath(exe).StartsWith(Path.GetFullPath(ForceEngineDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>"The Force Engine 1.30.000", from the program's version information.</summary>
    public static string ForceEngineDisplayName(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var version = (info.ProductVersion ?? info.FileVersion ?? string.Empty).Split(' ', '+')[0].Trim();
            return string.IsNullOrEmpty(version) || version == "0.0.0.0" ? "The Force Engine" : "The Force Engine " + version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "The Force Engine";
        }
    }

    /// <summary>
    /// Downloads the latest Windows release of The Force Engine from GitHub into the launcher's data folder
    /// and makes it portable. Updating keeps its settings and saved games. Returns the program's path.
    /// </summary>
    public async Task<string> DownloadForceEngineAsync(IProgress<(double Fraction, string Status)> progress, CancellationToken cancellationToken)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DOSBoxW11-Launcher/1.0");
        http.Timeout = TimeSpan.FromMinutes(10);

        progress.Report((0, "Looking for the latest release of The Force Engine…"));
        ReleaseAssetPicker.Asset? asset;
        try
        {
            var json = await http.GetStringAsync(ForceEngine.LatestReleaseApi, cancellationToken);
            asset = ForceEngine.PickWindowsZip(json);
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            throw new InvalidOperationException("Could not reach GitHub to find The Force Engine: " + ex.Message);
        }

        if (asset is null)
        {
            throw new InvalidOperationException("The latest release of The Force Engine has no Windows download.");
        }

        var tempZip = await DownloadZipAsync(http, asset.Url, $"The Force Engine {asset.Version}", progress, cancellationToken);
        try
        {
            progress.Report((0.92, "Installing…"));
            var installDir = ForceEngineDir;
            await Task.Run(
                () =>
                {
                    Directory.CreateDirectory(installDir);
                    ZipFile.ExtractToDirectory(tempZip, installDir, overwriteFiles: true);
                },
                cancellationToken);

            var exe = FindFile(installDir, ForceEngine.ExeName, 3)
                      ?? throw new InvalidOperationException("The download did not contain TheForceEngine.exe.");

            // A settings.ini next to the program makes TFE portable: its settings and saves stay in this folder.
            var ini = Path.Combine(Path.GetDirectoryName(exe)!, "settings.ini");
            if (!File.Exists(ini))
            {
                await File.WriteAllTextAsync(ini, string.Empty, cancellationToken);
            }

            progress.Report((1, $"The Force Engine {asset.Version} is installed."));
            return exe;
        }
        finally
        {
            TryDelete(tempZip);
        }
    }

    private static async Task<string> DownloadZipAsync(HttpClient http, string url, string label, IProgress<(double Fraction, string Status)> progress, CancellationToken cancellationToken)
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"dosboxw11-{Guid.NewGuid():N}.zip");
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1;
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = File.Create(tempZip);
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                done += read;
                if (total > 0)
                {
                    progress.Report((done / (double)total * 0.9, $"Downloading {label}… {done / 1048576.0:0.0} / {total / 1048576.0:0.0} MB"));
                }
            }

            return tempZip;
        }
        catch
        {
            TryDelete(tempZip);
            throw;
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
        }
    }

    private static string? FindFile(string folder, string name, int depth)
    {
        var direct = Path.Combine(folder, name);
        if (File.Exists(direct))
        {
            return direct;
        }

        if (depth == 0)
        {
            return null;
        }

        foreach (var sub in Directory.EnumerateDirectories(folder))
        {
            if (FindFile(sub, name, depth - 1) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Downloads the latest DOSBox Staging release for Windows from GitHub and installs it in the
    /// launcher's data folder. Returns the path of dosbox.exe.
    /// </summary>
    public async Task<string> DownloadStagingAsync(IProgress<(double Fraction, string Status)> progress, CancellationToken cancellationToken)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DOSBoxW11-Launcher/1.0");
        http.Timeout = TimeSpan.FromMinutes(10);

        progress.Report((0, "Looking for the latest DOSBox Staging release…"));
        var url = ReleaseAssetPicker.StagingFallbackUrl;
        var version = ReleaseAssetPicker.StagingFallbackVersion;
        try
        {
            var json = await http.GetStringAsync(ReleaseAssetPicker.StagingLatestReleaseApi, cancellationToken);
            var asset = ReleaseAssetPicker.PickWindowsZip(json, RuntimeInformation.OSArchitecture == Architecture.Arm64);
            if (asset is not null)
            {
                url = asset.Url;
                version = asset.Version;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // Use the known-good fallback release.
        }

        var tempZip = await DownloadZipAsync(http, url, $"DOSBox Staging {version}", progress, cancellationToken);
        try
        {
            progress.Report((0.92, "Installing…"));
            var installDir = Path.Combine(_paths.EngineDir, "staging");
            await Task.Run(
                () =>
                {
                    if (Directory.Exists(installDir))
                    {
                        Directory.Delete(installDir, recursive: true);
                    }

                    Directory.CreateDirectory(installDir);
                    ZipFile.ExtractToDirectory(tempZip, installDir);
                },
                cancellationToken);

            var exe = EngineLocator.FindInFolder(installDir, 2)
                      ?? throw new InvalidOperationException("The download did not contain dosbox.exe.");
            progress.Report((1, $"DOSBox Staging {version} is installed."));
            return exe;
        }
        finally
        {
            try
            {
                File.Delete(tempZip);
            }
            catch (IOException)
            {
            }
        }
    }
}
