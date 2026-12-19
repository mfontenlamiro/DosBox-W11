namespace DosBoxW11.Core.Models;

/// <summary>Whether a library entry can be played right away or still has to run its installer.</summary>
public enum GameStatus
{
    /// <summary>The game files are in place and a main executable is known.</summary>
    Ready,

    /// <summary>The game comes from installation media (CD image, floppy set, installer folder) and must be installed first.</summary>
    NeedsInstall,
}

/// <summary>How installation media is presented to the DOS installer.</summary>
public enum InstallMediaKind
{
    /// <summary>Mounted as a CD-ROM drive (D:).</summary>
    CdRom,

    /// <summary>Mounted as a floppy drive (A:).</summary>
    Floppy,
}

/// <summary>A game in the library.</summary>
public sealed class Game
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Title { get; set; } = "Untitled";

    public string? Developer { get; set; }

    public string? Publisher { get; set; }

    public int? Year { get; set; }

    public string? Genre { get; set; }

    /// <summary>The user's own notes.</summary>
    public string? Notes { get; set; }

    /// <summary>Description of the game, downloaded from Wikipedia.</summary>
    public string? Description { get; set; }

    /// <summary>Web page the description came from.</summary>
    public string? InfoUrl { get; set; }

    /// <summary>
    /// Name of the game in the DOS game database (libretro naming, e.g. <c>Lion King, The</c>).
    /// Used to find artwork. Null when the game has not been identified.
    /// </summary>
    public string? DatabaseName { get; set; }

    /// <summary>
    /// The file or folder the game was added from (a ZIP or 7z archive, a game folder, a CD image…), kept so
    /// that the Repository tab can tell it is already in the library even after it was extracted or installed.
    /// </summary>
    public string? SourcePath { get; set; }

    /// <summary>When the game was last identified / its information downloaded. Null means never.</summary>
    public DateTime? InfoCheckedUtc { get; set; }

    /// <summary>Host folder mounted as drive C: when the game is played. For installs this is the install target.</summary>
    public string GameFolder { get; set; } = string.Empty;

    /// <summary>Main executable, relative to <see cref="GameFolder"/> (e.g. <c>GAMES\DOOM\DOOM.EXE</c>).</summary>
    public string? Executable { get; set; }

    /// <summary>Optional command-line arguments passed to the executable.</summary>
    public string? ExecutableArguments { get; set; }

    /// <summary>Optional configuration utility (usually the sound setup program), relative to <see cref="GameFolder"/>.</summary>
    public string? SetupExecutable { get; set; }

    /// <summary>CD images mounted as D: when playing (absolute host paths). More than one image enables disc swapping.</summary>
    public List<string> CdImages { get; set; } = new();

    /// <summary>Floppy images mounted as A: when playing (absolute host paths).</summary>
    public List<string> FloppyImages { get; set; } = new();

    /// <summary>Folder that is mounted as a CD-ROM drive (D:) when playing, e.g. a copied CD.</summary>
    public string? CdFolder { get; set; }

    /// <summary>Installation source: a folder, or empty when <see cref="InstallImages"/> is used.</summary>
    public string? InstallSourceFolder { get; set; }

    /// <summary>Installation source images (CD or floppy images).</summary>
    public List<string> InstallImages { get; set; } = new();

    /// <summary>How the installation media is presented to the installer.</summary>
    public InstallMediaKind InstallMedia { get; set; } = InstallMediaKind.CdRom;

    /// <summary>Installer program, relative to the installation media root (e.g. <c>INSTALL.EXE</c>).</summary>
    public string? InstallerExecutable { get; set; }

    /// <summary>
    /// Custom DOS commands that replace the automatically generated start-up commands.
    /// Used for imported DOSBox / GOG configurations. Null means "generate automatically".
    /// </summary>
    public List<string>? CustomAutoexec { get; set; }

    public GameStatus Status { get; set; } = GameStatus.Ready;

    /// <summary>An automatic (unattended) install was tried and did not finish: the user has to install it.</summary>
    public bool AutoInstallFailed { get; set; }

    /// <summary>Why the automatic install did not work, shown on the game's page.</summary>
    public string? AutoInstallNote { get; set; }

    /// <summary>The installer is a Windows program: this is a Windows game that DOSBox cannot run.</summary>
    public bool IsWindowsGame { get; set; }

    /// <summary>
    /// The installer is a Windows program (a GOG.com offline installer) that installs a DOS game: it is run
    /// on Windows, not in DOSBox, and the installed game's own DOSBox settings are imported afterwards.
    /// </summary>
    public bool WindowsInstaller { get; set; }

    /// <summary>
    /// Play with The Force Engine instead of DOSBox (STAR WARS: Dark Forces only): native 4K, widescreen
    /// and HD textures. Install, setup and the DOS prompt still use DOSBox.
    /// </summary>
    public bool UseForceEngine { get; set; }

    /// <summary>Cover art (portrait). Absolute path, or null to use the generated placeholder.</summary>
    public string? CoverImage { get; set; }

    /// <summary>Wide banner image shown on the game page. Falls back to the cover or the latest screenshot.</summary>
    public string? HeroImage { get; set; }

    public bool Favorite { get; set; }

    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;

    public DateTime? LastPlayedUtc { get; set; }

    public long PlayTimeSeconds { get; set; }

    public int LaunchCount { get; set; }

    /// <summary>Per-game settings. Null means the game uses the global defaults.</summary>
    public GameSettings? CustomSettings { get; set; }

    public bool IsInstalled => Status == GameStatus.Ready;

    public GameSettings EffectiveSettings(AppSettings app) => CustomSettings ?? app.DefaultGameSettings;
}
