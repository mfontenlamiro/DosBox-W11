using System.IO.Compression;
using DosBoxW11.Core.Metadata;

namespace DosBoxW11.Core.Tests;

public class LaunchBoxIndexTests
{
    // Images and names come before the games here: the reader must not depend on the order.
    private const string Xml = """
        <?xml version="1.0" standalone="yes"?>
        <LaunchBox>
          <GameImage><DatabaseID>1</DatabaseID><FileName>1-eu.jpg</FileName><Type>Box - Front</Type><Region>Europe</Region></GameImage>
          <GameImage><DatabaseID>1</DatabaseID><FileName>1-na.jpg</FileName><Type>Box - Front</Type><Region>North America</Region></GameImage>
          <GameImage><DatabaseID>1</DatabaseID><FileName>1-shot.png</FileName><Type>Screenshot - Gameplay</Type></GameImage>
          <GameImage><DatabaseID>1</DatabaseID><FileName>1-back.jpg</FileName><Type>Box - Back</Type><Region>North America</Region></GameImage>
          <GameImage><DatabaseID>3</DatabaseID><FileName>3.jpg</FileName><Type>Box - Front</Type></GameImage>
          <GameAlternateName><AlternateName>Theme Park: Build It, Run It</AlternateName><DatabaseID>1</DatabaseID><Region>Europe</Region></GameAlternateName>
          <Game>
            <Name>Theme Park</Name>
            <ReleaseDate>1994-06-01T00:00:00-07:00</ReleaseDate>
            <Overview>Build and run your own amusement park.</Overview>
            <DatabaseID>1</DatabaseID>
            <Platform>MS-DOS</Platform>
            <Genres>Strategy;Simulation</Genres>
            <Developer>Bullfrog Productions</Developer>
            <Publisher>Electronic Arts</Publisher>
          </Game>
          <Game>
            <Name>Theme Park</Name>
            <ReleaseYear>1995</ReleaseYear>
            <DatabaseID>2</DatabaseID>
            <Platform>Sega Saturn</Platform>
          </Game>
          <Game>
            <Name>Lion King, The</Name>
            <ReleaseYear>1994</ReleaseYear>
            <DatabaseID>3</DatabaseID>
            <Platform>MS-DOS</Platform>
            <Overview/>
          </Game>
        </LaunchBox>
        """;

    private static LaunchBoxIndex Build(TempDir tmp)
    {
        var zip = Path.Combine(tmp.Path, "Metadata.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("Metadata.xml").Open()))
        {
            writer.Write(Xml);
        }

        return new LaunchBoxIndex(LaunchBoxIndex.ReadMetadataZip(zip));
    }

    [Fact]
    public void KeepsOnlyDosGamesWithTheirBestImages()
    {
        using var tmp = new TempDir();
        var index = Build(tmp);
        Assert.Equal(2, index.Games.Count);

        var park = index.Find("Theme Park", 1994)!;
        Assert.Equal(1, park.Id);
        Assert.Equal(1994, park.Year);
        Assert.Equal("1-na.jpg", park.Cover); // North America before Europe; never the back of the box
        Assert.Equal("1-shot.png", park.Screenshot);
        Assert.Equal("Strategy", park.MainGenre);
        Assert.Equal("Bullfrog Productions", park.Developer);
        Assert.Equal("Build and run your own amusement park.", park.Overview);
    }

    [Fact]
    public void FindsGamesByAlternateNameArticleOrDatabaseName()
    {
        using var tmp = new TempDir();
        var index = Build(tmp);
        Assert.Equal(1, index.Find("Theme Park - Build It, Run It", null)!.Id);
        Assert.Equal(3, index.Find("The Lion King", 1994)!.Id);
        Assert.Equal(3, index.Find("LIONKING", null, "Lion King, The (1994)(Virgin)")!.Id);
        Assert.Null(index.Find("Theme Park", 2001)); // too far from the game's year
        Assert.Null(index.Find("Theme Hospital", null));
    }

    [Fact]
    public void SavesAndLoadsTheSmallLocalFile()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "launchbox-dos.json.gz");
        LaunchBoxIndex.Save(Build(tmp).Games, file);
        var loaded = LaunchBoxIndex.Load(file)!;
        Assert.Equal("1-na.jpg", loaded.Find("Theme Park", 1994)!.Cover);
        Assert.Equal("https://images.launchbox-app.com/1-na.jpg", LaunchBoxIndex.ImageUrl("1-na.jpg"));
    }
}
