using DosBoxW11.Core.Detection;

namespace DosBoxW11.Core.Models;

/// <summary>
/// A game found in the repository folder: a collection of games that is browsed with covers and details
/// without adding the games to the library.
/// </summary>
public sealed class RepositoryItem
{
    /// <summary>Stable id derived from the path, used to name the downloaded artwork.</summary>
    public string Id { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public SourceKind Kind { get; set; }

    /// <summary>Size and date of the file or folder when it was analysed, to notice changes.</summary>
    public long Size { get; set; }

    public DateTime ModifiedUtc { get; set; }

    public string Title { get; set; } = string.Empty;

    public int? Year { get; set; }

    public string? Genre { get; set; }

    public string? Developer { get; set; }

    public string? Publisher { get; set; }

    /// <summary>Name in the DOS game database, when the game was recognised.</summary>
    public string? DatabaseName { get; set; }

    public string? Description { get; set; }

    public string? InfoUrl { get; set; }

    public string? CoverImage { get; set; }

    public string? HeroImage { get; set; }

    /// <summary>What adding the game to the library would do.</summary>
    public ImportOutcome Outcome { get; set; }

    /// <summary>Why the game can't be read or added, if so.</summary>
    public string? Note { get; set; }

    /// <summary>When artwork and description were last looked for (null: not yet).</summary>
    public DateTime? InfoCheckedUtc { get; set; }
}

/// <summary>The repository file: the folder it describes and what was found in it.</summary>
public sealed class RepositoryData
{
    public string? Folder { get; set; }

    /// <summary>How artwork was looked for; games without artwork are looked up again when it improves.</summary>
    public int InfoVersion { get; set; }

    public const int CurrentInfoVersion = 2;

    public List<RepositoryItem> Items { get; set; } = new();
}
