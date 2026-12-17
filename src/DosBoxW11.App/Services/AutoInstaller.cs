using System.Diagnostics;
using System.IO;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Engine;

namespace DosBoxW11.App.Services;

/// <summary>
/// Installs games without the user: each installer runs in a minimised DOSBox window that presses
/// Enter to accept the suggested choices. A watchdog closes installers that stop making progress.
/// Games that end up without an installed program are marked <c>AutoInstallFailed</c> (manual install).
/// </summary>
public static class AutoInstaller
{
    /// <summary>Longest time one installer may run.</summary>
    private static readonly TimeSpan MaxTime = TimeSpan.FromMinutes(10);

    /// <summary>Once the keys have been typed, an installer that writes nothing for this long is closed.</summary>
    private static readonly TimeSpan IdleTime = TimeSpan.FromSeconds(30);

    private static AppState State => AppState.Current;

    public static bool IsRunning { get; private set; }

    /// <summary>Automatic installs need DOSBox Staging's AUTOTYPE command.</summary>
    public static bool IsSupported =>
        State.Engines.Resolve(State.Settings) is { } engine && LaunchPlanBuilder.SupportsUnattendedInstall(engine.Kind);

    /// <summary>Installs the games one after another in the background, showing progress.</summary>
    public static async Task InstallAsync(IReadOnlyList<GameViewModel> games)
    {
        var todo = games.Where(g => g.NeedsInstall && !g.Model.IsWindowsGame).ToList();
        if (todo.Count == 0)
        {
            return;
        }

        if (IsRunning)
        {
            MainWindow.Instance?.ShowToast("Automatic installs are already running.");
            return;
        }

        if (!IsSupported)
        {
            await Prompts.InfoAsync("Automatic install is not available",
                "Automatic installs need DOSBox Staging. Open Settings → DOSBox engine and download it, then try again.");
            return;
        }

        IsRunning = true;
        var installed = new List<string>();
        var failed = new List<string>();
        var windows = new List<string>();
        try
        {
            using var activity = Activity.Begin("Installing games automatically…", canCancel: true);
            for (var i = 0; i < todo.Count; i++)
            {
                // Wait while the user plays something.
                while (State.Launcher.IsBusy && !activity.Token.IsCancellationRequested)
                {
                    activity.Report($"Automatic install paused while you play ({i + 1} of {todo.Count} next)");
                    await Task.Delay(2000);
                }

                if (activity.Token.IsCancellationRequested)
                {
                    break;
                }

                var game = todo[i];
                if (!game.NeedsInstall)
                {
                    continue;
                }

                activity.Report($"Installing {i + 1} of {todo.Count}: {game.Title}");
                var ok = await InstallOneAsync(game, activity.Token);
                if (ok is null)
                {
                    break; // stopped by the user
                }

                if (ok.Value)
                {
                    installed.Add(game.Title);
                }
                else if (game.Model.IsWindowsGame)
                {
                    windows.Add(game.Title);
                }
                else
                {
                    failed.Add($"{game.Title}: {game.Model.AutoInstallNote}");
                }
            }
        }
        finally
        {
            IsRunning = false;
        }

        MainWindow.Instance?.LibraryPage.RefreshView();
        if (installed.Count > 0 && State.Settings.DownloadGameInfo)
        {
            _ = State.Info.IdentifyLibraryAsync(onlyNew: true);
        }

        if (installed.Count + failed.Count + windows.Count == 0)
        {
            return;
        }

        var message = installed.Count == 1 ? "1 game was installed and is ready to play." : $"{installed.Count} games were installed and are ready to play.";
        if (failed.Count > 0)
        {
            message += $"\n\n{failed.Count} game(s) could not be installed automatically. They are marked MANUAL INSTALL: open one and click INSTALL to run its installer yourself.\n• "
                       + string.Join("\n• ", failed.Take(15)) + (failed.Count > 15 ? $"\n…and {failed.Count - 15} more" : string.Empty);
        }

        if (windows.Count > 0)
        {
            message += $"\n\n{windows.Count} are Windows games, not DOS games. DOSBox can't run them; they are marked WINDOWS GAME.\n• "
                       + string.Join("\n• ", windows.Take(10)) + (windows.Count > 10 ? $"\n…and {windows.Count - 10} more" : string.Empty);
        }

        await Prompts.InfoAsync("Automatic install finished", message);
    }

    /// <summary>Runs one installer. Returns true when an installed game was found, false when not, null when stopped.</summary>
    private static async Task<bool?> InstallOneAsync(GameViewModel game, CancellationToken userToken)
    {
        var model = game.Model;
        if (string.IsNullOrWhiteSpace(model.InstallerExecutable))
        {
            return Fail(game, "No installer program is set for this game.");
        }

        await Task.Run(() => CollectionScanner.UpgradeGogInstaller(model));
        if (model.WindowsInstaller && !model.IsWindowsGame)
        {
            return await GogInstaller.InstallAsync(game, unattended: true, userToken);
        }

        if (!string.IsNullOrEmpty(model.InstallSourceFolder)
            && await Task.Run(() => ExecutableScanner.IsWindowsProgram(Path.Combine(model.InstallSourceFolder, model.InstallerExecutable))))
        {
            model.IsWindowsGame = true;
            return Fail(game, "This is a Windows game: its installer is a Windows program. DOSBox runs DOS games only, so it can't be installed or played here.");
        }

        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(userToken);
        Task<SessionResult> run;
        try
        {
            run = State.Launcher.RunAsync(game, LaunchMode.Install, unattended: true, watchdog.Token);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or EngineMissingException)
        {
            Trace.WriteLine(ex);
            return Fail(game, "DOSBox could not start: " + ex.Message);
        }

        var stoppedByWatchdog = false;
        var started = DateTime.UtcNow;
        var lastChange = started;
        long lastSignature = -1;
        while (!run.IsCompleted)
        {
            await Task.WhenAny(run, Task.Delay(5000));
            if (run.IsCompleted)
            {
                break;
            }

            var signature = await Task.Run(() => FolderSignature(model.GameFolder));
            var now = DateTime.UtcNow;
            if (signature != lastSignature)
            {
                lastSignature = signature;
                lastChange = now;
            }

            var typingDone = now - started > LaunchPlanBuilder.UnattendedTypingTime;
            if (now - started > MaxTime || (typingDone && now - lastChange > IdleTime))
            {
                stoppedByWatchdog = true;
                watchdog.Cancel(); // closes DOSBox
            }
        }

        try
        {
            await run;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or EngineMissingException)
        {
            Trace.WriteLine(ex);
            return userToken.IsCancellationRequested ? null : Fail(game, "DOSBox could not start: " + ex.Message);
        }

        if (userToken.IsCancellationRequested)
        {
            return null;
        }

        var (best, setup, _) = await Task.Run(() => GameImporter.FindInstalledGame(model.GameFolder));
        if (best is null)
        {
            var seconds = (DateTime.UtcNow - started).TotalSeconds;
            return Fail(game, stoppedByWatchdog
                ? "The installer kept waiting for an answer that can't be given automatically, so it was closed."
                : seconds < 20
                    ? "The installer closed right away without installing anything. It may need files from another disc, or it may not be a DOS installer."
                    : "The installer finished, but no installed game was found.");
        }

        GameActions.MarkInstalled(game, best.RelativePath, setup?.RelativePath);
        return true;
    }

    private static bool Fail(GameViewModel game, string note)
    {
        game.Model.AutoInstallFailed = true;
        game.Model.AutoInstallNote = note;
        State.SaveLibrary();
        game.Refresh();
        return false;
    }

    /// <summary>Changes whenever files are added to or grow in the folder.</summary>
    private static long FolderSignature(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return 0;
            }

            long count = 0, size = 0;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                count++;
                size += file.Length;
            }

            return (count * 1_000_003) ^ size;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return -2;
        }
    }
}
