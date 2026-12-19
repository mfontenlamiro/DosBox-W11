using System.Collections.ObjectModel;
using System.Windows.Media;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Metadata;

namespace DosBoxW11.App.ViewModels;

/// <summary>
/// One game of the repository with all its versions ("A-Train (1992)(Maxis)", "A-Train (1992)(Maxis)(Rev)"…):
/// shown as a single cover, the versions are listed in its details.
/// </summary>
public sealed class RepositoryGroupViewModel : ObservableObject
{
    public RepositoryGroupViewModel(string key)
    {
        Key = key;
    }

    /// <summary>The normalised title the versions share.</summary>
    public string Key { get; }

    public ObservableCollection<RepositoryItemViewModel> Versions { get; } = new();

    private RepositoryItemViewModel? _main;

    /// <summary>The version whose cover and details are shown: one with artwork and a description if possible.</summary>
    public RepositoryItemViewModel Main => _main ??=
        Versions.OrderByDescending(v => v.HasCover)
            .ThenByDescending(v => v.HasDescription)
            .ThenByDescending(v => v.IsRecognised)
            .ThenBy(v => v.Model.Path, StringComparer.OrdinalIgnoreCase)
            .First();

    public string Title => Main.Title;

    public string Initials => Main.Initials;

    public Brush PlaceholderBrush => Main.PlaceholderBrush;

    public string? CoverPath => Main.CoverPath;

    public bool HasCover => CoverPath is not null;

    public string? HeroPath => Versions.Select(v => v.OwnHeroPath).FirstOrDefault(h => h is not null) ?? CoverPath;

    public bool HasHero => HeroPath is not null;

    public string Subtitle => Main.Subtitle;

    public string DescriptionText => Versions.FirstOrDefault(v => v.HasDescription)?.DescriptionText ?? Main.DescriptionText;

    public string YearText => Main.YearText;

    public string GenreText => Main.GenreText;

    public string DeveloperText => Main.DeveloperText;

    public string PublisherText => Versions.Select(v => v.Model.Publisher).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? "—";

    public string? InfoUrl => Versions.Select(v => v.Model.InfoUrl).FirstOrDefault(u => !string.IsNullOrEmpty(u));

    public bool HasInfoUrl => InfoUrl is not null;

    public bool IsRecognised => Versions.Any(v => v.IsRecognised);

    public bool InLibrary => Versions.Any(v => v.InLibrary);

    public int Count => Versions.Count;

    public bool HasSeveralVersions => Count > 1;

    public string VersionCountText => Count == 1 ? "1 version" : $"{Count} versions";

    public string VersionsTitle => Count == 1 ? "Your copy" : $"Versions ({Count})";

    /// <summary>The best thing that can be done with any of the versions.</summary>
    private RepositoryItemViewModel Best =>
        Versions.OrderByDescending(v => v.InLibrary)
            .ThenByDescending(v => v.IsInstalled)
            .ThenBy(v => v.Model.Outcome switch
            {
                ImportOutcome.Ready => 0,
                ImportOutcome.NeedsInstall => 1,
                ImportOutcome.WindowsOnly => 2,
                _ => 3,
            })
            .First();

    public string BadgeText => Best.BadgeText;

    public Brush BadgeBrush => Best.BadgeBrush;

    public string StatusText => Count == 1
        ? Versions[0].StatusText
        : InLibrary
            ? Versions.Any(v => v.IsInstalled)
                ? "This game is already in your library and installed. Adding another version would install it twice."
                : "This game is already in your library. Adding another version would add it twice."
            : "Pick the version you want below and add it to your library.";

    public bool AnyReady => Versions.Any(v => v.Model.Outcome == ImportOutcome.Ready);

    public bool AnyNeedsInstall => Versions.Any(v => v.Model.Outcome == ImportOutcome.NeedsInstall);

    public bool NoneCanBeAdded => Versions.All(v => v.Model.Outcome is ImportOutcome.NoProgram or ImportOutcome.WindowsOnly);

    /// <summary>The single version that can be added, for the quick "Add" in the right-click menu.</summary>
    public RepositoryItemViewModel? OnlyAddable => Versions.Count(v => v.CanAdd) == 1 ? Versions.First(v => v.CanAdd) : null;

    public bool Matches(string query) =>
        Versions.Any(v => v.Matches(query));

    public void Refresh()
    {
        _main = null;
        OnAllPropertiesChanged();
    }

    /// <summary>The key that puts versions of the same game together.</summary>
    public static string KeyFor(RepositoryItemViewModel item)
    {
        var key = DosGameDatabase.NormalizeTitle(item.Title);
        return key.Length == 0 ? item.Model.Path.ToUpperInvariant() : key;
    }
}
