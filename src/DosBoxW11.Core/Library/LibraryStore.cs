using System.Text.Json;
using System.Text.Json.Serialization;
using DosBoxW11.Core.Models;

namespace DosBoxW11.Core.Library;

/// <summary>Loads and saves the game library and the launcher settings as JSON.</summary>
public sealed class LibraryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly AppPaths _paths;
    private readonly object _gate = new();

    public LibraryStore(AppPaths paths)
    {
        _paths = paths;
    }

    public List<Game> LoadGames()
    {
        var games = Load<LibraryFile>(_paths.LibraryFile)?.Games ?? new List<Game>();
        foreach (var g in games)
        {
            g.CdImages ??= new List<string>();
            g.FloppyImages ??= new List<string>();
            g.InstallImages ??= new List<string>();
        }

        return games;
    }

    public void SaveGames(IEnumerable<Game> games) =>
        Save(_paths.LibraryFile, new LibraryFile { Games = games.ToList() });

    public RepositoryData LoadRepository()
    {
        MoveLegacyRepository();
        var data = Load<RepositoryData>(_paths.RepositoryFile) ?? new RepositoryData();
        data.Items ??= new List<RepositoryItem>();

        // Artwork is found by its file name, so the launcher's folder can be moved.
        foreach (var item in data.Items)
        {
            item.CoverImage = Relocate(item.CoverImage);
            item.HeroImage = Relocate(item.HeroImage);
        }

        return data;
    }

    private string? Relocate(string? image)
    {
        if (string.IsNullOrEmpty(image) || File.Exists(image))
        {
            return image;
        }

        var here = Path.Combine(_paths.RepositoryArtDir, Path.GetFileName(image));
        return File.Exists(here) ? here : image;
    }

    /// <summary>Earlier versions kept the repository data in the data folder: move it next to the launcher.</summary>
    private void MoveLegacyRepository()
    {
        if (File.Exists(_paths.RepositoryFile) || !File.Exists(_paths.LegacyRepositoryFile)
            || string.Equals(Path.GetFullPath(_paths.RepositoryFile), Path.GetFullPath(_paths.LegacyRepositoryFile), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_paths.RepositoryArtDir);
            if (Directory.Exists(_paths.LegacyRepositoryArtDir))
            {
                foreach (var file in Directory.EnumerateFiles(_paths.LegacyRepositoryArtDir))
                {
                    File.Move(file, Path.Combine(_paths.RepositoryArtDir, Path.GetFileName(file)), overwrite: true);
                }

                Directory.Delete(_paths.LegacyRepositoryArtDir, recursive: true);
            }

            File.Move(_paths.LegacyRepositoryFile, _paths.RepositoryFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leave it where it is; the repository is read again if needed.
        }
    }

    public void SaveRepository(RepositoryData data) => Save(_paths.RepositoryFile, data);

    public AppSettings LoadSettings() => Load<AppSettings>(_paths.SettingsFile) ?? new AppSettings();

    public void SaveSettings(AppSettings settings) => Save(_paths.SettingsFile, settings);

    private T? Load<T>(string file)
        where T : class
    {
        lock (_gate)
        {
            if (!File.Exists(file))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(file), JsonOptions);
            }
            catch (JsonException)
            {
                // Keep a copy of the unreadable file so nothing is lost, then start fresh.
                var backup = file + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                File.Copy(file, backup, overwrite: true);
                return null;
            }
        }
    }

    private void Save<T>(string file, T value)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions));
            File.Move(temp, file, overwrite: true);
        }
    }

    private sealed class LibraryFile
    {
        public int Version { get; set; } = 1;

        public List<Game> Games { get; set; } = new();
    }
}
