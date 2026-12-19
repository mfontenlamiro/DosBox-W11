using System.IO;
using System.Windows.Media;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;

namespace DosBoxW11.App.ViewModels;

/// <summary>A game in the repository, as shown in the Repository tab.</summary>
public sealed class RepositoryItemViewModel : ObservableObject
{
    private static readonly Brush ReadyBrush = Frozen(Color.FromArgb(0xE6, 0x2E, 0xA0, 0x43));
    private static readonly Brush InstallBrush = Frozen(Color.FromArgb(0xE6, 0xD9, 0x77, 0x06));
    private static readonly Brush GreyBrush = Frozen(Color.FromArgb(0xE6, 0x55, 0x5B, 0x66));
    private static readonly Brush LibraryBrush = Frozen(Color.FromArgb(0xE6, 0x1F, 0x6F, 0xEB));

    private LibraryMatch _match = LibraryMatch.None;

    private string? _coverPath;
    private string? _heroPath;

    public RepositoryItemViewModel(RepositoryItem model)
    {
        Model = model;
        CheckFiles();
    }

    /// <summary>Looks for the artwork files once, not on every redraw.</summary>
    private void CheckFiles()
    {
        _coverPath = Model.CoverImage is { } c && File.Exists(c) ? c : null;
        _heroPath = Model.HeroImage is { } h && File.Exists(h) ? h : null;
    }

    public RepositoryItem Model { get; private set; }

    public string Title => Model.Title;

    public string Initials => GameViewModel.InitialsFor(Title);

    public Brush PlaceholderBrush => GameViewModel.PlaceholderFor(Title);

    public string? CoverPath => _coverPath;

    public bool HasCover => CoverPath is not null;

    public string? OwnHeroPath => _heroPath;

    public string? HeroPath => _heroPath ?? CoverPath;

    public bool HasHero => HeroPath is not null;

    /// <summary>"1990 · Strategy · Bullfrog".</summary>
    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (Model.Year is { } y)
            {
                parts.Add(y.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (!string.IsNullOrWhiteSpace(Model.Genre))
            {
                parts.Add(Model.Genre!);
            }

            if (!string.IsNullOrWhiteSpace(Model.Developer ?? Model.Publisher))
            {
                parts.Add((Model.Developer ?? Model.Publisher)!);
            }

            return parts.Count == 0 ? KindText : string.Join("  ·  ", parts);
        }
    }

    public string? Description => Model.Description;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Model.Description);

    public string DescriptionText => HasDescription
        ? Model.Description!
        : Model.InfoCheckedUtc is null
            ? "Looking for a description…"
            : "No description was found for this game.";

    /// <summary>The library game this one matches: the same files, or the same game added from another copy.</summary>
    public LibraryMatch Match
    {
        get => _match;
        set
        {
            if (value.Kind != _match.Kind || !ReferenceEquals(value.Game, _match.Game) || value.Game?.Status != _installedStatus)
            {
                _match = value;
                _installedStatus = value.Game?.Status;
                OnAllPropertiesChanged();
            }
        }
    }

    private GameStatus? _installedStatus;

    public bool InLibrary => _match.Kind != LibraryMatchKind.None;

    /// <summary>In the library and installed (ready to play).</summary>
    public bool IsInstalled => _match.Game?.Status == GameStatus.Ready;

    /// <summary>The game of the library that matches, for "Show in library".</summary>
    public Game? LibraryGame => _match.Game;

    // A copy of a game that is already in the library can still be added, after a warning.
    public bool CanAdd => _match.Kind != LibraryMatchKind.SameFiles && Model.Outcome is ImportOutcome.Ready or ImportOutcome.NeedsInstall;

    public bool NeedsInstall => Model.Outcome == ImportOutcome.NeedsInstall;

    public bool IsRecognised => Model.DatabaseName is not null;

    public string BadgeText => InLibrary
        ? IsInstalled ? "INSTALLED" : "IN LIBRARY"
        : Model.Outcome switch
        {
            ImportOutcome.Ready => "READY TO PLAY",
            ImportOutcome.NeedsInstall => "NEEDS INSTALLING",
            ImportOutcome.WindowsOnly => "WINDOWS GAME",
            _ => "CAN'T BE ADDED",
        };

    public Brush BadgeBrush => InLibrary
        ? LibraryBrush
        : Model.Outcome switch
        {
            ImportOutcome.Ready => ReadyBrush,
            ImportOutcome.NeedsInstall => InstallBrush,
            _ => GreyBrush,
        };

    public string StatusText => InLibrary
        ? _match.Kind == LibraryMatchKind.SameFiles
            ? IsInstalled ? "This game is already in your library and installed." : "This game is already in your library, waiting to be installed."
            : $"You already have this game in your library ('{_match.Game!.Title}'), added from another copy. Adding this one too would install it twice."
        : Model.Outcome switch
        {
            ImportOutcome.Ready => "Ready to play: add it to your library and play it right away.",
            ImportOutcome.NeedsInstall => "This game has to be installed. Adding it starts the installation; the installed game goes to your games folder.",
            ImportOutcome.WindowsOnly => "This is a Windows game, not a DOS game, so it can't be played here.",
            _ => Model.Note is { Length: > 0 } note ? $"This game can't be added: {note}" : "No DOS program or installer was found, so this game can't be added.",
        };

    public string AddButtonText => NeedsInstall ? "Add and install" : "Add to library";

    public string KindText => Model.Kind switch
    {
        SourceKind.Archive => Path.GetExtension(Model.Path).ToLowerInvariant() == ".7z" ? "7z archive" : "ZIP archive",
        SourceKind.CdImage => "CD image",
        SourceKind.FloppyImage => "Floppy images",
        _ => "Folder",
    };

    public string SizeText => Model.Size switch
    {
        <= 0 => "—",
        < 1024 * 1024 => $"{Model.Size / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{Model.Size / (1024.0 * 1024):0.0} MB",
        _ => $"{Model.Size / (1024.0 * 1024 * 1024):0.00} GB",
    };

    /// <summary>The file or folder name: what tells the versions of a game apart.</summary>
    public string VersionName => Path.GetFileName(Model.Path.TrimEnd('\\', '/'));

    /// <summary>"ZIP archive · 12.3 MB · Ready to play".</summary>
    public string VersionDetails => $"{KindText}  ·  {SizeText}  ·  {ShortStatus}";

    private string ShortStatus => InLibrary
        ? _match.Kind == LibraryMatchKind.SameGame ? "Same game in your library" : IsInstalled ? "Installed" : "In your library"
        : Model.Outcome switch
        {
            ImportOutcome.Ready => "Ready to play",
            ImportOutcome.NeedsInstall => "Needs installing",
            ImportOutcome.WindowsOnly => "Windows game",
            _ => "Can't be added",
        };

    public string AddShortText => NeedsInstall ? "Install" : "Add";

    public string YearText => Model.Year?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—";

    public string GenreText => Model.Genre ?? "—";

    public string DeveloperText => Model.Developer ?? "—";

    public string PublisherText => Model.Publisher ?? "—";

    public bool HasInfoUrl => !string.IsNullOrEmpty(Model.InfoUrl);

    public void Update(RepositoryItem model)
    {
        Model = model;
        CheckFiles();
        OnAllPropertiesChanged();
    }

    public void Refresh()
    {
        CheckFiles();
        OnAllPropertiesChanged();
    }

    public bool Matches(string query) =>
        Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Path.GetFileName(Model.Path).Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || (Model.Developer?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false)
        || (Model.Publisher?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false)
        || (Model.Genre?.Contains(query, StringComparison.CurrentCultureIgnoreCase) ?? false);

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
