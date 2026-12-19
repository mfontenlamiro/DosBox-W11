namespace DosBoxW11.Core.Models;

/// <summary>Which DOSBox flavour the launcher drives.</summary>
public enum EngineKind
{
    /// <summary>DOSBox Staging: modern, maintained fork with CRT shaders, image adjustments, MT-32, Voodoo (recommended).</summary>
    Staging,

    /// <summary>DOSBox-X: best compatibility for Windows 3.x / 9x era software and long file names.</summary>
    DosBoxX,

    /// <summary>The original DOSBox 0.74.</summary>
    Classic,
}

public enum AppTheme
{
    System,
    Dark,
    Light,
}

/// <summary>Global launcher settings.</summary>
public sealed class AppSettings
{
    /// <summary>Path to the engine executable (dosbox.exe / dosbox-x.exe). Empty means auto-detect.</summary>
    public string? EnginePath { get; set; }

    /// <summary>Engine flavour. Null means detect from the executable.</summary>
    public EngineKind? EngineKindOverride { get; set; }

    /// <summary>The Force Engine program (TheForceEngine.exe), used for Dark Forces. Empty means the launcher's own copy.</summary>
    public string? ForceEnginePath { get; set; }

    /// <summary>TFE settings files the 4K / HD settings were already written to (once each, so later changes made in TFE stay).</summary>
    public List<string> ForceEngineConfiguredFiles { get; set; } = new();

    /// <summary>Folder where archives are extracted and games are installed. Empty means the default data folder.</summary>
    public string? GamesFolder { get; set; }

    /// <summary>A folder holding a collection of games, shown in the Repository tab (null: none).</summary>
    public string? RepositoryFolder { get; set; }

    /// <summary>How artwork was looked for; library games without a cover are looked up again when it improves.</summary>
    public int InfoLookupVersion { get; set; }

    /// <summary>
    /// Index of the monitor games run on, in the order SDL enumerates them on Windows
    /// (the primary monitor is always 0). Default: primary monitor.
    /// </summary>
    public int GameDisplayIndex { get; set; }

    /// <summary>Watch the game window and move it back to the game monitor if it ever appears elsewhere.</summary>
    public bool KeepGameOnGameMonitor { get; set; } = true;

    /// <summary>Confine the mouse cursor to the game monitor while the game window has focus.</summary>
    public bool ConfineCursorToGameMonitor { get; set; } = true;

    /// <summary>Minimise the launcher while a game is running and restore it afterwards.</summary>
    public bool MinimizeWhilePlaying { get; set; } = true;

    /// <summary>Width of the game list on the left of the library, in pixels.</summary>
    public double SidebarWidth { get; set; } = DefaultSidebarWidth;

    public const double DefaultSidebarWidth = 340;

    /// <summary>Hide DOSBox start-up messages so games start straight away.</summary>
    public bool QuietStartup { get; set; } = true;

    /// <summary>Folder with Roland MT-32 / CM-32L ROM files.</summary>
    public string? Mt32RomFolder { get; set; }

    /// <summary>General MIDI SoundFont (.sf2) used by FluidSynth.</summary>
    public string? SoundFont { get; set; }

    public AppTheme Theme { get; set; } = AppTheme.Dark;

    /// <summary>Default view sort order on the library page.</summary>
    public string LibrarySort { get; set; } = "Name";

    /// <summary>Settings used by every game that has no custom settings.</summary>
    public GameSettings DefaultGameSettings { get; set; } = new();

    /// <summary>True once the first-run setup has been completed.</summary>
    public bool FirstRunCompleted { get; set; }

    /// <summary>Download cover art and game information automatically when games are added.</summary>
    public bool DownloadGameInfo { get; set; } = true;

    /// <summary>Version of the stored settings, used to upgrade older settings files.</summary>
    public int SettingsVersion { get; set; }

    public const int CurrentSettingsVersion = 2;

    /// <summary>
    /// Brings settings saved by an older version up to date. Returns true when anything changed.
    /// Version 2: "Automatic" CPU speed (the old default) becomes "Match the game's era".
    /// </summary>
    public bool Upgrade(IEnumerable<Game> games)
    {
        if (SettingsVersion >= CurrentSettingsVersion)
        {
            return false;
        }

        if (SettingsVersion < 2)
        {
            if (DefaultGameSettings.CpuSpeed == CpuSpeedMode.Auto)
            {
                DefaultGameSettings.CpuSpeed = CpuSpeedMode.Era;
            }

            foreach (var game in games)
            {
                if (game.CustomSettings is { CpuSpeed: CpuSpeedMode.Auto } custom)
                {
                    custom.CpuSpeed = CpuSpeedMode.Era;
                }
            }
        }

        SettingsVersion = CurrentSettingsVersion;
        return true;
    }
}
