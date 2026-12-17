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

        var tempZip = Path.Combine(Path.GetTempPath(), $"dosbox-staging-{Guid.NewGuid():N}.zip");
        try
        {
            using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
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
                        progress.Report((done / (double)total * 0.9, $"Downloading DOSBox Staging {version}… {done / 1048576.0:0.0} / {total / 1048576.0:0.0} MB"));
                    }
                }
            }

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
