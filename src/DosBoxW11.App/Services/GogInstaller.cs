using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;

namespace DosBoxW11.App.Services;

/// <summary>
/// Installs games from GOG.com offline installers (setup_*.exe). These are Windows programs (Inno Setup)
/// that hold a DOS game with its own DOSBox configuration: they run on Windows, silently, into the game
/// folder, and the installed game's DOSBox settings are imported afterwards.
/// </summary>
public static class GogInstaller
{
    /// <summary>Large installers read from a network share can take a while.</summary>
    private static readonly TimeSpan MaxTime = TimeSpan.FromMinutes(60);

    private static AppState State => AppState.Current;

    /// <summary>
    /// Runs the installer. <paramref name="unattended"/> hides its window; otherwise its progress window shows.
    /// Returns true when a DOS game was installed and is ready, false when not (the reason is in the game's
    /// AutoInstallNote), null when the user stopped it.
    /// </summary>
    public static async Task<bool?> InstallAsync(GameViewModel game, bool unattended, CancellationToken userToken)
    {
        var m = game.Model;
        var source = m.InstallSourceFolder ?? string.Empty;
        var installer = Path.Combine(source, m.InstallerExecutable ?? string.Empty);
        if (!File.Exists(installer))
        {
            return Fail(game, $"The installer was not found: {installer}");
        }

        var target = m.GameFolder;
        Directory.CreateDirectory(target);

        // An installer that asks for administrator rights does not see mapped drives such as Z:, so use network paths.
        var psi = new ProcessStartInfo(Native.ToNetworkPath(installer))
        {
            UseShellExecute = true,
            WorkingDirectory = Native.ToNetworkPath(source),
            Arguments = (unattended ? "/VERYSILENT" : "/SILENT")
                        + $" /SP- /SUPPRESSMSGBOXES /NORESTART /NOICONS /LANG=english /DIR=\"{target.TrimEnd('\\')}\"",
        };
        State.Launcher.Log($"Installing '{game.Title}' with its GOG installer: {psi.FileName} {psi.Arguments}");

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return Fail(game, "Windows asked for permission to run the installer and it was not given.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return Fail(game, "The installer could not be started: " + ex.Message);
        }

        if (process is null)
        {
            return Fail(game, "The installer could not be started.");
        }

        using (process)
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(userToken))
        {
            limit.CancelAfter(MaxTime);
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // An installer running as administrator cannot be closed from here.
                }

                if (userToken.IsCancellationRequested)
                {
                    return null;
                }

                return Fail(game, "The installer did not finish within an hour, so it was stopped.");
            }

            var code = SafeExitCode(process);
            State.Launcher.Log($"GOG installer for '{game.Title}' exited with code {code}.");
            if (code is not 0 and not 8)
            {
                return Fail(game, code switch
                {
                    2 or 5 => "The installer was cancelled.",
                    _ => $"The installer stopped with an error (code {code}).",
                });
            }
        }

        return await ImportInstalledAsync(game);
    }

    /// <summary>Imports the DOS game the installer put in the game folder, with its own DOSBox settings.</summary>
    private static async Task<bool> ImportInstalledAsync(GameViewModel game)
    {
        var m = game.Model;
        var a = await Task.Run(() => GameImporter.AnalyzeFolder(m.GameFolder));
        if (a.ImportedConfig is not null || a.SuggestedGame is not null)
        {
            if (a.ImportedConfig is { } config)
            {
                m.CustomAutoexec = config.Autoexec.ToList();
                if (config.HasSettings && m.CustomSettings is null)
                {
                    m.CustomSettings = config.Settings;
                }
            }

            m.InfoCheckedUtc = null; // look the game up again now that its files are here
            GameActions.MarkInstalled(game, a.SuggestedGame?.RelativePath, a.SuggestedSetup?.RelativePath);
            return true;
        }

        if (Directory.EnumerateFileSystemEntries(m.GameFolder, "scummvm*", SearchOption.AllDirectories).Any())
        {
            return Fail(game, $"This GOG version plays through ScummVM instead of DOSBox, which DOSBox W11 does not support yet. The installed files were kept in {m.GameFolder}.");
        }

        if (a.WindowsPrograms.Count > 0)
        {
            // A Windows game: remove what the installer put on disk.
            m.IsWindowsGame = true;
            await UninstallAsync(m.GameFolder);
            return Fail(game, "This is a Windows game, not a DOS game, so DOSBox can't run it. The installed files were removed again.");
        }

        return Fail(game, "The installer finished, but no DOS game was found in the game folder.");
    }

    private static async Task UninstallAsync(string folder)
    {
        try
        {
            var uninstaller = Directory.EnumerateFiles(folder, "unins*.exe").FirstOrDefault();
            if (uninstaller is not null)
            {
                using var p = Process.Start(new ProcessStartInfo(uninstaller, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART") { UseShellExecute = true });
                if (p is not null)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                    await p.WaitForExitAsync(cts.Token);
                }
            }

            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            Trace.WriteLine(ex);
        }
    }

    private static bool Fail(GameViewModel game, string note)
    {
        game.Model.AutoInstallFailed = true;
        game.Model.AutoInstallNote = note;
        State.Launcher.Log($"Install of '{game.Title}' failed: {note}");
        State.SaveLibrary();
        game.Refresh();
        return false;
    }

    private static int SafeExitCode(Process p)
    {
        try
        {
            return p.ExitCode;
        }
        catch (InvalidOperationException)
        {
            return -1;
        }
    }
}
