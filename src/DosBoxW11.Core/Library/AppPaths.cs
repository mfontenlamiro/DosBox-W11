namespace DosBoxW11.Core.Library;

/// <summary>
/// Locations of the launcher's data. By default everything lives in %LOCALAPPDATA%\DOSBoxW11.
/// If a file named <c>portable.txt</c> sits next to the launcher executable, data is kept in a
/// <c>Data</c> folder beside it instead (portable / USB-stick mode).
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string dataRoot, string? repositoryDir = null)
    {
        DataRoot = dataRoot;
        RepositoryDir = repositoryDir ?? Path.Combine(dataRoot, "Repository");
    }

    public string DataRoot { get; }

    public string LibraryFile => Path.Combine(DataRoot, "library.json");

    public string SettingsFile => Path.Combine(DataRoot, "settings.json");

    public string ConfigsDir => Path.Combine(DataRoot, "configs");

    public string MappersDir => Path.Combine(DataRoot, "mappers");

    public string CapturesRoot => Path.Combine(DataRoot, "captures");

    public string CoversDir => Path.Combine(DataRoot, "covers");

    /// <summary>
    /// Where the Repository tab keeps what it found and the artwork it downloaded: a "Repository" folder next
    /// to the launcher (or in the data folder when the launcher's folder can't be written to).
    /// </summary>
    public string RepositoryDir { get; }

    /// <summary>What was found in the repository folder (see <see cref="Models.RepositoryItem"/>).</summary>
    public string RepositoryFile => Path.Combine(RepositoryDir, "repository.json");

    /// <summary>Artwork downloaded for games in the repository.</summary>
    public string RepositoryArtDir => Path.Combine(RepositoryDir, "art");

    /// <summary>Where earlier versions kept the repository data.</summary>
    public string LegacyRepositoryFile => Path.Combine(DataRoot, "repository.json");

    public string LegacyRepositoryArtDir => Path.Combine(DataRoot, "repository-art");

    public string EngineDir => Path.Combine(DataRoot, "engine");

    public string DefaultGamesDir => Path.Combine(DataRoot, "Games");

    public string LogsDir => Path.Combine(DataRoot, "logs");

    /// <summary>Downloaded copy of the DOS game database.</summary>
    public string GameDbFile => Path.Combine(DataRoot, "gamedb", "DOS.dat");

    public string CapturesFor(string gameId) => Path.Combine(CapturesRoot, gameId);

    public string ConfigFor(string gameId) => Path.Combine(ConfigsDir, gameId + ".conf");

    public string MapperFor(string gameId) => Path.Combine(MappersDir, gameId + ".map");

    public static AppPaths Resolve(string appDirectory)
    {
        if (File.Exists(Path.Combine(appDirectory, "portable.txt")))
        {
            return new AppPaths(Path.Combine(appDirectory, "Data"), Path.Combine(appDirectory, "Repository"));
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
        {
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        }

        var dataRoot = Path.Combine(local, "DOSBoxW11");
        var nextToApp = Path.Combine(appDirectory, "Repository");
        return new AppPaths(dataRoot, CanWrite(nextToApp) ? nextToApp : null);
    }

    /// <summary>True if files can be created in <paramref name="folder"/> (it is created if needed).</summary>
    private static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, ".write-test");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    public void EnsureCreated()
    {
        foreach (var dir in new[] { DataRoot, ConfigsDir, MappersDir, CapturesRoot, CoversDir, LogsDir })
        {
            Directory.CreateDirectory(dir);
        }
    }
}
