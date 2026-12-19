using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Engine;

namespace DosBoxW11.App.Services;

/// <summary>Result of a finished game session.</summary>
public sealed record SessionResult(GameViewModel Game, LaunchMode Mode, TimeSpan Duration, int ExitCode, bool Unattended = false);

/// <summary>Starts games through the DOSBox engine, keeps them on the game monitor and records play time.</summary>
public sealed class GameLauncher
{
    private readonly AppState _state;
    private Process? _process;
    private GameWindowGuard? _guard;
    private DispatcherTimer? _clock;

    public GameLauncher(AppState state)
    {
        _state = state;
    }

    public event EventHandler<GameViewModel>? Started;

    public event EventHandler<SessionResult>? Finished;

    public GameViewModel? Running { get; private set; }

    public LaunchMode RunningMode { get; private set; }

    public bool IsBusy => Running is not null;

    /// <summary>The running session is an unattended install in the background.</summary>
    public bool RunningUnattended { get; private set; }

    /// <summary>
    /// Starts the game and returns when the engine process exits. <paramref name="unattended"/> runs an
    /// installer in a minimised window that presses Enter by itself; cancelling closes the engine.
    /// </summary>
    public async Task<SessionResult> RunAsync(GameViewModel game, LaunchMode mode, bool unattended = false, CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            throw new InvalidOperationException($"{Running!.Title} is already running. Close it first.");
        }

        var useForceEngine = mode == LaunchMode.Play && game.Model.UseForceEngine;
        var psi = useForceEngine ? PrepareForceEngine(game) : await PrepareDosBoxAsync(game, mode, unattended);

        var process = Process.Start(psi) ?? throw new InvalidOperationException("The engine did not start.");
        _process = process;
        Running = game;
        RunningMode = mode;
        RunningUnattended = unattended;
        game.IsRunning = true;
        game.SessionTime = TimeSpan.Zero;

        var started = DateTime.UtcNow;
        var target = MonitorService.GetTarget(_state.Settings.GameDisplayIndex);
        if (unattended)
        {
            _ = MinimizeWhenShownAsync(process);
        }
        else if (target is not null && (_state.Settings.KeepGameOnGameMonitor || _state.Settings.ConfineCursorToGameMonitor))
        {
            _guard = new GameWindowGuard(process, target, _state.Settings.KeepGameOnGameMonitor, _state.Settings.ConfineCursorToGameMonitor);
        }

        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => game.SessionTime = DateTime.UtcNow - started;
        _clock.Start();

        if (mode == LaunchMode.Play)
        {
            game.Model.LaunchCount++;
            game.Model.LastPlayedUtc = DateTime.UtcNow;
            _state.SaveLibrary();
        }

        Started?.Invoke(this, game);

        using (cancellationToken.Register(Stop))
        {
            await process.WaitForExitAsync(CancellationToken.None);
        }

        _clock.Stop();
        _guard?.Dispose();
        _guard = null;
        var duration = DateTime.UtcNow - started;
        var exitCode = SafeExitCode(process);
        process.Dispose();
        _process = null;
        Running = null;
        RunningUnattended = false;
        game.IsRunning = false;

        if (mode == LaunchMode.Play)
        {
            game.Model.PlayTimeSeconds += (long)duration.TotalSeconds;
            game.Model.LastPlayedUtc = DateTime.UtcNow;
            _state.SaveLibrary();
        }

        Log($"'{game.Title}' closed after {duration:hh\\:mm\\:ss} (exit code {exitCode}).");
        game.Refresh();
        var result = new SessionResult(game, mode, duration, exitCode, unattended);
        Finished?.Invoke(this, result);
        return result;
    }

    /// <summary>Writes the DOSBox configuration for this launch and returns how to start DOSBox.</summary>
    private async Task<ProcessStartInfo> PrepareDosBoxAsync(GameViewModel game, LaunchMode mode, bool unattended)
    {
        var engine = _state.Engines.Resolve(_state.Settings)
                     ?? throw new EngineMissingException();

        var folder = game.Model.GameFolder;
        var runsFromMedia = game.Model.Executable is { Length: > 2 } exe && exe[1] == ':';
        if (mode == LaunchMode.Install || (runsFromMedia && !string.IsNullOrWhiteSpace(folder)))
        {
            // Install target, or the C: drive used for saved games of a game that runs from its CD.
            Directory.CreateDirectory(folder);
        }
        else if (game.Model.CustomAutoexec is null && !Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException(
                $"The game folder was not found:\n{folder}\n\nIf you moved the game, open its settings and choose the new folder.");
        }

        Directory.CreateDirectory(_state.Paths.CapturesFor(game.Id));
        var plan = LaunchPlanBuilder.Build(game.Model, _state.Settings, _state.Paths, engine.Path, engine.Kind, mode, unattended);
        Directory.CreateDirectory(Path.GetDirectoryName(plan.ConfigPath)!);
        await File.WriteAllTextAsync(plan.ConfigPath, plan.ConfigText);
        Log($"Launching '{game.Title}' ({mode}) with {engine.DisplayName}: {engine.Path} {string.Join(' ', plan.Arguments)}");
        foreach (var warning in plan.Warnings)
        {
            Log("  warning: " + warning);
        }

        var psi = new ProcessStartInfo(plan.EnginePath)
        {
            WorkingDirectory = plan.WorkingDirectory,
            UseShellExecute = false,
        };
        foreach (var arg in plan.Arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        return psi;
    }

    /// <summary>
    /// Points The Force Engine at the game's data and returns how to start Dark Forces with it. The 4K / HD
    /// settings are written once per TFE settings file, so changes made later in TFE's own menus stay.
    /// </summary>
    private ProcessStartInfo PrepareForceEngine(GameViewModel game)
    {
        var exe = _state.Engines.ResolveForceEngine(_state.Settings)
                  ?? throw new ForceEngineMissingException();
        var data = ForceEngine.FindDataFolder(game.Model)
                   ?? throw new InvalidOperationException(
                       $"DARK.GOB was not found in the game folder:\n{game.Model.GameFolder}\n\nThe Force Engine plays STAR WARS: Dark Forces only.");
        var missing = ForceEngine.MissingFiles(data);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"The Force Engine needs all of the game's data in one folder, but these are missing from\n{data}:\n\n{string.Join(", ", missing)}\n\n" +
                "Copy them from the game CD (a full install has them all), or play with DOSBox.");
        }

        var portable = _state.Engines.IsOwnForceEngine(exe);
        var settingsFile = ForceEngine.SettingsFileFor(exe, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), portable);
        var configured = _state.Settings.ForceEngineConfiguredFiles;
        var firstTime = !configured.Contains(settingsFile, StringComparer.OrdinalIgnoreCase);
        var existing = File.Exists(settingsFile) ? File.ReadAllText(settingsFile) : null;
        Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
        File.WriteAllText(settingsFile, ForceEngine.ConfigureSettings(existing, data, applyHdDefaults: firstTime));
        if (firstTime)
        {
            configured.Add(settingsFile);
            _state.SaveSettings();
        }

        var args = ForceEngine.BuildArguments(data);
        Log($"Launching '{game.Title}' with The Force Engine: {exe} {string.Join(' ', args)} (data: {data}, settings: {settingsFile}{(firstTime ? ", 4K settings applied" : string.Empty)})");
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        return psi;
    }

    /// <summary>Force-closes the running game.</summary>
    public void Stop()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>Minimises an unattended installer's window as soon as it appears, without taking focus.</summary>
    private static async Task MinimizeWhenShownAsync(Process process)
    {
        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(250);
            try
            {
                if (process.HasExited)
                {
                    return;
                }

                var windows = GameWindowGuard.FindProcessWindows((uint)process.Id).ToList();
                if (windows.Count > 0)
                {
                    foreach (var hwnd in windows)
                    {
                        Native.ShowWindow(hwnd, Native.SW_SHOWMINNOACTIVE);
                    }

                    return;
                }
            }
            catch (InvalidOperationException)
            {
                return;
            }
        }
    }

    /// <summary>Brings the running game's window to the front.</summary>
    public void Focus()
    {
        if (_process is null)
        {
            return;
        }

        foreach (var hwnd in GameWindowGuard.FindProcessWindows((uint)_process.Id))
        {
            Native.ShowWindow(hwnd, Native.SW_RESTORE);
            Native.SetForegroundWindow(hwnd);
            break;
        }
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

    /// <summary>Appends a line to launcher.log.</summary>
    public void Log(string message)
    {
        try
        {
            var file = Path.Combine(_state.Paths.LogsDir, "launcher.log");
            var info = new FileInfo(file);
            if (info.Exists && info.Length > 2_000_000)
            {
                info.Delete();
            }

            File.AppendAllText(file, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Thrown when a game is set to play with The Force Engine and it is not installed.</summary>
public sealed class ForceEngineMissingException : Exception
{
    public ForceEngineMissingException()
        : base("The Force Engine is not installed. Download it from the game's page or from Settings, or choose an existing TheForceEngine.exe in Settings.")
    {
    }
}

/// <summary>Thrown when no DOSBox engine is installed or configured.</summary>
public sealed class EngineMissingException : Exception
{
    public EngineMissingException()
        : base("No DOSBox engine was found. Open Settings and download DOSBox Staging, or choose an existing dosbox.exe.")
    {
    }
}
