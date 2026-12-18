using System.IO;
using System.Windows.Media;
using DosBoxW11.Core.Models;

namespace DosBoxW11.App.ViewModels;

/// <summary>Presentation wrapper around a library <see cref="Game"/>.</summary>
public sealed class GameViewModel : ObservableObject
{
    private static readonly (Color A, Color B)[] Palettes =
    {
        (Color.FromRgb(0x1F, 0x6F, 0xEB), Color.FromRgb(0x6A, 0x2C, 0xD8)),
        (Color.FromRgb(0xE8, 0x4A, 0x5F), Color.FromRgb(0x8E, 0x2D, 0xE2)),
        (Color.FromRgb(0x11, 0x99, 0x8E), Color.FromRgb(0x38, 0xEF, 0x7D)),
        (Color.FromRgb(0xF7, 0x97, 0x1E), Color.FromRgb(0xD3, 0x3F, 0x49)),
        (Color.FromRgb(0x00, 0x8C, 0xBA), Color.FromRgb(0x1A, 0x23, 0x7E)),
        (Color.FromRgb(0x83, 0x60, 0xC3), Color.FromRgb(0x2E, 0xBF, 0x91)),
        (Color.FromRgb(0xC0, 0x39, 0x2B), Color.FromRgb(0x30, 0x2B, 0x63)),
        (Color.FromRgb(0x2C, 0x3E, 0x50), Color.FromRgb(0x4C, 0xA1, 0xAF)),
    };

    private bool _isRunning;
    private bool _selectMode;
    private bool _isMarked;
    private TimeSpan _sessionTime;

    public GameViewModel(Game game, string capturesDir)
    {
        Model = game;
        CapturesDir = capturesDir;
    }

    public Game Model { get; }

    public string CapturesDir { get; }

    public string Id => Model.Id;

    public string Title => Model.Title;

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (Model.Year is { } y)
            {
                parts.Add(y.ToString());
            }

            if (!string.IsNullOrWhiteSpace(Model.Developer))
            {
                parts.Add(Model.Developer!);
            }

            if (!string.IsNullOrWhiteSpace(Model.Genre))
            {
                parts.Add(Model.Genre!);
            }

            return string.Join("  ·  ", parts);
        }
    }

    public string? CoverPath => Model.CoverImage is { } c && File.Exists(c) ? c : null;

    public bool HasCover => CoverPath is not null;

    /// <summary>Wide image for the game page: hero image, latest screenshot or cover.</summary>
    public string? HeroPath =>
        (Model.HeroImage is { } h && File.Exists(h) ? h : null) ?? Screenshots.FirstOrDefault() ?? CoverPath;

    public bool HasHero => HeroPath is not null;

    public string Initials => InitialsFor(Title);

    public Brush PlaceholderBrush => PlaceholderFor(Title);

    /// <summary>One or two letters for a cover placeholder ("Monkey Island" → "MI").</summary>
    internal static string InitialsFor(string title)
    {
        {
            var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => char.IsLetterOrDigit(w[0]))
                .ToList();
            return words.Count switch
            {
                0 => "?",
                1 => words[0].Length > 1 ? words[0][..2].ToUpperInvariant() : words[0].ToUpperInvariant(),
                _ => string.Concat(words.Take(2).Select(w => char.ToUpperInvariant(w[0]))),
            };
        }
    }

    /// <summary>A gradient that is always the same for the same title, for games without cover art.</summary>
    internal static Brush PlaceholderFor(string title)
    {
        {
            var hash = 0;
            foreach (var c in title)
            {
                hash = (hash * 31) + c;
            }

            var (a, b) = Palettes[Math.Abs(hash % Palettes.Length)];
            var brush = new LinearGradientBrush(a, b, 45);
            brush.Freeze();
            return brush;
        }
    }

    public bool IsInstalled => Model.Status == GameStatus.Ready;

    public bool NeedsInstall => Model.Status == GameStatus.NeedsInstall;

    /// <summary>An automatic install was tried and failed: the user has to run the installer.</summary>
    public bool ManualInstallNeeded => NeedsInstall && Model.AutoInstallFailed && !Model.IsWindowsGame;

    public bool IsWindowsGame => NeedsInstall && Model.IsWindowsGame;

    public string StatusText => IsRunning ? "Playing now" : IsInstalled ? "Ready to play" : IsWindowsGame ? "Windows game (not DOS)" : ManualInstallNeeded ? "Manual install needed" : "Needs installing";

    /// <summary>"1994 · Strategy" for the game list (the developer when there is no genre).</summary>
    public string ListDetails
    {
        get
        {
            var parts = new List<string>();
            if (Model.Year is { } y)
            {
                parts.Add(y.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            var kind = !string.IsNullOrWhiteSpace(Model.Genre) ? Model.Genre : Model.Developer;
            if (!string.IsNullOrWhiteSpace(kind))
            {
                parts.Add(kind!);
            }

            return parts.Count == 0 ? StatusText : string.Join("  ·  ", parts);
        }
    }

    /// <summary>Icon for the game's state in the game list: play (ready), wrench (to install), window (Windows game).</summary>
    public Wpf.Ui.Controls.SymbolRegular StatusSymbol =>
        IsRunning ? Wpf.Ui.Controls.SymbolRegular.Play24
        : IsInstalled ? Wpf.Ui.Controls.SymbolRegular.PlayCircle24
        : IsWindowsGame ? Wpf.Ui.Controls.SymbolRegular.Window24
        : Wpf.Ui.Controls.SymbolRegular.Wrench24;

    public Brush StatusBrush =>
        IsRunning ? RunningBrush
        : IsInstalled ? ReadyBrush
        : IsWindowsGame ? WindowsBrush
        : ManualInstallNeeded ? ManualBrush
        : InstallBrush;

    private static readonly Brush ReadyBrush = Frozen(Color.FromRgb(0x2E, 0xA0, 0x43));
    private static readonly Brush RunningBrush = Frozen(Color.FromRgb(0x3F, 0xB9, 0x50));
    private static readonly Brush InstallBrush = Frozen(Color.FromRgb(0xD9, 0x77, 0x06));
    private static readonly Brush ManualBrush = Frozen(Color.FromRgb(0xE0, 0x4F, 0x3A));
    private static readonly Brush WindowsBrush = Frozen(Color.FromRgb(0x8B, 0x94, 0x9E));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public bool CanTryAutoInstall => NeedsInstall && !Model.IsWindowsGame;

    public string AutoInstallButtonText => Model.AutoInstallFailed ? "Try automatic install again" : "Try automatic install";

    public string InstallBadgeText => IsWindowsGame ? "WINDOWS GAME" : ManualInstallNeeded ? "MANUAL INSTALL" : "NEEDS INSTALL";

    public string InstallHintTitle => IsWindowsGame
        ? "This is a Windows game"
        : ManualInstallNeeded
        ? "This game could not be installed automatically"
        : "This game needs to be installed";

    public string InstallHintText => IsWindowsGame
        ? "Its installer is a Windows program. DOSBox runs DOS games only, so this game can't be installed or played here. You can remove it from the library."
        : ManualInstallNeeded && Model.WindowsInstaller
        ? $"{Model.AutoInstallNote} Click INSTALL to run the GOG installer again; its progress window shows what happens."
        : ManualInstallNeeded
        ? $"{Model.AutoInstallNote} Click INSTALL to run the installer yourself: install to drive C: and accept the suggested folder, then exit the installer. DOSBox W11 then finds the game."
        : Model.WindowsInstaller
        ? "This game comes with its GOG.com installer. Click INSTALL: it runs on Windows without asking anything, then the game is played with GOG's own DOSBox settings."
        : "Click INSTALL to run the original installer in its own window: install to drive C: and exit the installer when it is done. Or let DOSBox W11 try to install it by itself.";

    public bool Favorite
    {
        get => Model.Favorite;
        set
        {
            if (Model.Favorite != value)
            {
                Model.Favorite = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>The library list shows tick boxes to delete several games.</summary>
    public bool SelectMode
    {
        get => _selectMode;
        set => Set(ref _selectMode, value);
    }

    /// <summary>Ticked in the library list for deleting.</summary>
    public bool IsMarked
    {
        get => _isMarked;
        set => Set(ref _isMarked, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (Set(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusSymbol));
                OnPropertyChanged(nameof(StatusBrush));
                OnPropertyChanged(nameof(PrimaryActionText));
            }
        }
    }

    /// <summary>Elapsed time of the current play session.</summary>
    public TimeSpan SessionTime
    {
        get => _sessionTime;
        set
        {
            if (Set(ref _sessionTime, value))
            {
                OnPropertyChanged(nameof(SessionTimeText));
            }
        }
    }

    public string SessionTimeText => SessionTime.ToString(SessionTime.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss");

    public string PlayTimeText
    {
        get
        {
            var t = TimeSpan.FromSeconds(Model.PlayTimeSeconds);
            if (t.TotalMinutes < 1)
            {
                return Model.LaunchCount > 0 ? "Less than a minute" : "Never played";
            }

            return t.TotalHours >= 1 ? $"{t.TotalHours:0.#} hours" : $"{(int)t.TotalMinutes} minutes";
        }
    }

    public string LastPlayedText
    {
        get
        {
            if (Model.LastPlayedUtc is not { } last)
            {
                return "Never";
            }

            var local = last.ToLocalTime().Date;
            var today = DateTime.Now.Date;
            if (local == today)
            {
                return "Today";
            }

            if (local == today.AddDays(-1))
            {
                return "Yesterday";
            }

            return local.ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        }
    }

    public string AddedText => Model.AddedUtc.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-US"));

    public bool HasNotes => !string.IsNullOrWhiteSpace(Model.Notes);

    public bool HasSetup => !string.IsNullOrWhiteSpace(Model.SetupExecutable) && IsInstalled;

    public string PrimaryActionText => IsRunning ? "RUNNING" : IsInstalled ? "PLAY" : "INSTALL";

    public string ExecutableText => Model.Executable ?? "(not selected)";

    public IReadOnlyList<string> Screenshots => _screenshots ??= LoadScreenshots();

    private IReadOnlyList<string>? _screenshots;

    private IReadOnlyList<string> LoadScreenshots()
    {
        {
            try
            {
                if (!Directory.Exists(CapturesDir))
                {
                    return Array.Empty<string>();
                }

                return Directory.EnumerateFiles(CapturesDir, "*.png", SearchOption.AllDirectories)
                    .Concat(Directory.EnumerateFiles(CapturesDir, "*.jpg", SearchOption.AllDirectories))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .Take(24)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }
    }

    public bool HasScreenshots => Screenshots.Count > 0;

    /// <summary>Re-reads every derived property after the model changed.</summary>
    public void Refresh()
    {
        _screenshots = null;
        OnAllPropertiesChanged();
    }
}
