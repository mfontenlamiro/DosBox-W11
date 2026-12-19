using DosBoxW11.Core.Metadata;
using Xunit;

namespace DosBoxW11.Core.Tests;

public class ThumbnailIndexTests
{
    private static readonly ThumbnailIndex Index = ThumbnailIndex.Parse(new[]
    {
        "Named_Boxarts/Cadaver (1990).png",
        "Named_Boxarts/Cadaver (1991).png",
        "Named_Boxarts/Cadaver (Demo).png",
        "Named_Boxarts/Cadaver.png",
        "Named_Boxarts/Day 4, The_ Icarus.png",
        "Named_Snaps/Theme Park.png",
        "Named_Titles/Theme Park.png",
        "Named_Logos/Theme Park.png",
        "README.md",
    });

    [Fact]
    public void ReadsOnlyBoxesSnapsAndTitleScreens() => Assert.Equal(7, Index.Count);

    [Fact]
    public void PrefersTheImageOfTheGamesYear()
    {
        Assert.Equal("Cadaver (1991)", Index.Find(ArtworkKind.Boxart, "Cadaver", "Cadaver", 1991));
        Assert.Equal("Cadaver", Index.Find(ArtworkKind.Boxart, "Cadaver", "Cadaver", null));
    }

    [Fact]
    public void FindsArtByTitleWhenTheGameIsNotRecognised()
    {
        Assert.Equal("Cadaver (1990)", Index.Find(ArtworkKind.Boxart, null, "CADAVER", 1990));
        Assert.Equal("Theme Park", Index.Find(ArtworkKind.Title, null, "Theme Park", 1994));
        Assert.Null(Index.Find(ArtworkKind.Boxart, null, "Theme Park", 1994));
    }

    [Fact]
    public void MatchesNamesWithSubtitlesAndArticles()
    {
        Assert.Equal(ThumbnailIndex.Key("The Day 4: Icarus"), ThumbnailIndex.Key("Day 4, The_ Icarus"));
        Assert.Equal("Day 4, The_ Icarus", Index.Find(ArtworkKind.Boxart, null, "The Day 4: Icarus", null));
    }

    [Fact]
    public void FindsNothingForUnknownGames() =>
        Assert.Null(Index.Find(ArtworkKind.Boxart, "Nonexistent Game (1993)(Nobody)", "Nonexistent Game", 1993));
}
