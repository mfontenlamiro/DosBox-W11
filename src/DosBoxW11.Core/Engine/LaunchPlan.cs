using System.Text.RegularExpressions;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Engine;

/// <summary>What a launch should do inside DOS.</summary>
public enum LaunchMode
{
    /// <summary>Start the game and close DOSBox when it exits.</summary>
    Play,

    /// <summary>Run the installer from the installation media into the game folder.</summary>
    Install,

    /// <summary>Run the game's setup / sound configuration program.</summary>
    Setup,

    /// <summary>Open a DOS prompt with all drives mounted (troubleshooting).</summary>
    DosPrompt,
}

/// <summary>Everything needed to start the engine process.</summary>
public sealed record LaunchPlan(
    string EnginePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    string ConfigPath,
    string ConfigText,
    IReadOnlyList<string> Warnings);

/// <summary>Turns a library entry into engine command line + configuration.</summary>
public static partial class LaunchPlanBuilder
{
    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex DriveQualifiedRegex();

    /// <summary>
    /// Keys typed into an installer that runs without the user: Enter accepts the default choice of
    /// nearly every DOS installer (install, drive C:, suggested folder, "Yes", "Continue").
    /// </summary>
    public const int UnattendedWaitSeconds = 6;

    public const double UnattendedPaceSeconds = 2.5;

    public const int UnattendedKeyCount = 40;

    /// <summary>How long the unattended installer keeps pressing keys.</summary>
    public static TimeSpan UnattendedTypingTime =>
        TimeSpan.FromSeconds(UnattendedWaitSeconds + (UnattendedPaceSeconds * UnattendedKeyCount));

    /// <summary>Only DOSBox Staging has the AUTOTYPE command needed for unattended installs.</summary>
    public static bool SupportsUnattendedInstall(EngineKind engine) => engine == EngineKind.Staging;

    public static LaunchPlan Build(Game game, AppSettings app, AppPaths paths, string enginePath, EngineKind engine, LaunchMode mode, bool unattended = false)
    {
        var warnings = new List<string>();
        var settings = game.EffectiveSettings(app);
        if (unattended)
        {
            // Run the installer in a window, quietly and at full speed.
            settings = settings.Clone();
            settings.Fullscreen = false;
            settings.CpuSpeed = CpuSpeedMode.Max;
        }

        var autoexec = BuildAutoexec(game, mode, engine, warnings, settings, unattended);

        var ctx = new DosBoxConfigBuilder.Context(
            game,
            settings,
            app,
            engine,
            paths.MapperFor(game.Id),
            paths.CapturesFor(game.Id));

        var ini = DosBoxConfigBuilder.Build(ctx, autoexec);
        if (unattended && engine == EngineKind.Staging)
        {
            ini.Set("sdl", "pause_when_inactive", false);
            ini.Set("sdl", "mute_when_inactive", true);
        }

        var configPath = mode == LaunchMode.Play ? paths.ConfigFor(game.Id) : paths.ConfigFor(game.Id + "-" + mode.ToString().ToLowerInvariant());

        var args = engine switch
        {
            EngineKind.Staging => new List<string> { "--noprimaryconf", "--nolocalconf", "--conf", configPath },
            EngineKind.DosBoxX => new List<string> { "-nopromptfolder", "-fastlaunch", "-conf", configPath },
            _ => new List<string> { "-conf", configPath, "-noconsole" },
        };

        var workingDir = Path.GetDirectoryName(enginePath) ?? Environment.CurrentDirectory;
        return new LaunchPlan(enginePath, args, workingDir, configPath, ini.ToString(), warnings);
    }

    /// <summary>Builds the DOS commands that mount the drives and start the right program.</summary>
    public static List<string> BuildAutoexec(Game game, LaunchMode mode, EngineKind engine, List<string>? warnings = null, GameSettings? settings = null, bool unattended = false)
    {
        warnings ??= new List<string>();
        var preLaunch = (settings ?? game.CustomSettings)?.PreLaunchCommands;
        var lines = new List<string> { "@echo off" };

        if (mode == LaunchMode.Install)
        {
            AddInstallCommands(game, engine, lines, warnings, preLaunch, unattended);
            return lines;
        }

        if (game.CustomAutoexec is { Count: > 0 } custom)
        {
            AddCustomAutoexec(game, custom, mode, lines);
            return lines;
        }

        var program = mode switch
        {
            LaunchMode.Setup => game.SetupExecutable,
            LaunchMode.Play => game.Executable,
            _ => null,
        };

        // Decide what to mount as C:. Normally the game folder; if the program lives below a folder
        // whose name is not DOS 8.3 compatible, mount the program's own folder instead so DOS can reach it.
        var mountRoot = game.GameFolder;
        string? programDir = null;
        string? programFile = null;
        string? programDrive = null;

        if (!string.IsNullOrWhiteSpace(program))
        {
            if (DriveQualifiedRegex().IsMatch(program))
            {
                // Runs straight from another drive (e.g. D:\GAME.EXE on a CD).
                programDrive = program[..1].ToUpperInvariant();
                var rest = program[3..];
                programDir = Path.GetDirectoryName(rest.Replace('\\', '/'))?.Replace('/', '\\') ?? string.Empty;
                programFile = Path.GetFileName(rest.Replace('\\', '/'));
            }
            else
            {
                var rel = program.Replace('/', '\\');
                var dir = Path.GetDirectoryName(rel.Replace('\\', '/'))?.Replace('/', '\\') ?? string.Empty;
                programFile = Path.GetFileName(rel.Replace('\\', '/'));
                if (dir.Length > 0 && !DosPath.IsDosAddressable(dir) && engine != EngineKind.DosBoxX)
                {
                    mountRoot = Path.Combine(game.GameFolder, dir);
                    programDir = string.Empty;
                    warnings.Add($"The folder '{dir}' has names longer than 8.3 characters; it is mounted directly as drive C:.");
                }
                else
                {
                    programDir = dir;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(mountRoot))
        {
            lines.Add($"mount c {DosPath.Quote(mountRoot)}");
        }

        AddMediaMounts(game, engine, lines);
        AddPreLaunch(preLaunch, lines);

        var drive = programDrive ?? "C";
        lines.Add(drive + ":");
        if (!string.IsNullOrEmpty(programDir))
        {
            lines.Add("cd \\" + FormatDosDir(programDir, engine));
        }

        if (programFile is null)
        {
            if (mode != LaunchMode.DosPrompt)
            {
                warnings.Add("No program is selected for this game.");
            }

            return lines; // DOS prompt (or nothing to run)
        }

        if (mode == LaunchMode.DosPrompt)
        {
            return lines;
        }

        lines.Add(RunCommand(programFile, mode == LaunchMode.Play ? game.ExecutableArguments : null));
        lines.Add("exit");
        return lines;
    }

    private static void AddCustomAutoexec(Game game, List<string> custom, LaunchMode mode, List<string> lines)
    {
        foreach (var line in custom)
        {
            var t = line.Trim();
            if (t.Equals("@echo off", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (mode != LaunchMode.Play)
            {
                // For setup / prompt only keep the drive set-up lines.
                var first = t.TrimStart('@').Split(' ', 2)[0].ToLowerInvariant();
                if (first is not ("mount" or "imgmount" or "config" or "set" or "loadfix" or "keyb"))
                {
                    continue;
                }
            }

            lines.Add(line);
        }

        if (mode == LaunchMode.Play)
        {
            if (!custom.Any(l => l.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase)))
            {
                lines.Add("exit");
            }

            return;
        }

        if (mode == LaunchMode.Setup && !string.IsNullOrWhiteSpace(game.SetupExecutable))
        {
            var rel = game.SetupExecutable!.Replace('/', '\\');
            var drive = DriveQualifiedRegex().IsMatch(rel) ? rel[..1] : "C";
            var path = DriveQualifiedRegex().IsMatch(rel) ? rel[3..] : rel;
            var dir = Path.GetDirectoryName(path.Replace('\\', '/'))?.Replace('/', '\\') ?? string.Empty;
            lines.Add(drive.ToUpperInvariant() + ":");
            if (dir.Length > 0)
            {
                lines.Add("cd \\" + DosPath.ToDos(dir));
            }

            lines.Add(RunCommand(Path.GetFileName(path.Replace('\\', '/')), null));
            lines.Add("exit");
        }
    }

    private static string InstallerDirectory(Game game)
    {
        var rel = (game.InstallerExecutable ?? string.Empty).Replace('\\', '/');
        return Path.GetDirectoryName(rel)?.Replace('/', '\\') ?? string.Empty;
    }

    private static void AddInstallCommands(Game game, EngineKind engine, List<string> lines, List<string> warnings, string? preLaunch, bool unattended = false)
    {
        lines.Add($"mount c {DosPath.Quote(game.GameFolder)}");

        var drive = game.InstallMedia == InstallMediaKind.Floppy ? "A" : "D";
        var installerMounted = false;
        if (game.InstallImages.Count > 0)
        {
            var images = string.Join(' ', game.InstallImages.Select(DosPath.Quote));
            lines.Add(game.InstallMedia == InstallMediaKind.Floppy
                ? $"{ImageMount(engine)} a {images} -t floppy"
                : $"{ImageMount(engine)} d {images} -t iso");
        }
        else if (!string.IsNullOrWhiteSpace(game.InstallSourceFolder))
        {
            var source = game.InstallSourceFolder!;
            var installerDir = InstallerDirectory(game);
            if (installerDir.Length > 0 && !DosPath.IsDosAddressable(installerDir) && engine != EngineKind.DosBoxX)
            {
                // DOS only sees 8.3 names, so it cannot "cd" into a long folder name: mount that folder itself.
                source = Path.Combine(source, installerDir);
                installerMounted = true;
                warnings.Add($"The installer's folder '{installerDir}' has names longer than 8.3 characters; it is mounted directly as drive {drive}:.");
            }

            lines.Add(game.InstallMedia == InstallMediaKind.Floppy
                ? $"mount a {DosPath.Quote(source)} -t floppy"
                : $"mount d {DosPath.Quote(source)} -t cdrom");
        }
        else
        {
            warnings.Add("No installation media is set for this game.");
        }

        AddPreLaunch(preLaunch, lines);
        lines.Add(drive + ":");
        if (string.IsNullOrWhiteSpace(game.InstallerExecutable))
        {
            warnings.Add("No installer program is set; a DOS prompt will open on the installation drive.");
            return;
        }

        var rel = game.InstallerExecutable!.Replace('/', '\\');
        var dir = InstallerDirectory(game);
        if (dir.Length > 0 && !installerMounted)
        {
            lines.Add("cd \\" + DosPath.ToDos(dir));
        }

        if (unattended && SupportsUnattendedInstall(engine))
        {
            var keys = string.Join(' ', Enumerable.Repeat("enter", UnattendedKeyCount));
            lines.Add(FormattableString.Invariant($"autotype -w {UnattendedWaitSeconds} -p {UnattendedPaceSeconds} {keys}"));
        }

        lines.Add(RunCommand(Path.GetFileName(rel.Replace('\\', '/')), null));
        lines.Add("exit");
    }

    /// <summary>DOSBox Staging 0.83+ mounts images with MOUNT (IMGMOUNT is deprecated); other engines use IMGMOUNT.</summary>
    private static string ImageMount(EngineKind engine) => engine == EngineKind.Staging ? "mount" : "imgmount";

    private static void AddMediaMounts(Game game, EngineKind engine, List<string> lines)
    {
        if (game.CdImages.Count > 0)
        {
            lines.Add($"{ImageMount(engine)} d {string.Join(' ', game.CdImages.Select(DosPath.Quote))} -t iso");
        }
        else if (!string.IsNullOrWhiteSpace(game.CdFolder))
        {
            lines.Add($"mount d {DosPath.Quote(game.CdFolder!)} -t cdrom");
        }

        if (game.FloppyImages.Count > 0)
        {
            lines.Add($"{ImageMount(engine)} a {string.Join(' ', game.FloppyImages.Select(DosPath.Quote))} -t floppy");
        }
    }

    private static void AddPreLaunch(string? pre, List<string> lines)
    {
        if (string.IsNullOrWhiteSpace(pre))
        {
            return;
        }

        foreach (var line in pre.Replace("\r\n", "\n").Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                lines.Add(line.TrimEnd());
            }
        }
    }

    private static string FormatDosDir(string dir, EngineKind engine)
    {
        if (DosPath.IsDosAddressable(dir))
        {
            return DosPath.ToDos(dir);
        }

        // DOSBox-X has long file name support, so quote the long path.
        return engine == EngineKind.DosBoxX ? "\"" + dir.Replace('/', '\\') + "\"" : DosPath.ToDos(dir);
    }

    private static string RunCommand(string file, string? args)
    {
        var cmd = file.ToUpperInvariant();
        if (cmd.EndsWith(".BAT", StringComparison.Ordinal))
        {
            // CALL returns to autoexec after the batch file so DOSBox still closes afterwards.
            cmd = "call " + cmd;
        }

        return string.IsNullOrWhiteSpace(args) ? cmd : cmd + " " + args.Trim();
    }
}
