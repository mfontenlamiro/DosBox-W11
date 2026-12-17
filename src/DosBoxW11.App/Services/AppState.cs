using System.Collections.ObjectModel;
using System.IO;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Models;

namespace DosBoxW11.App.Services;

/// <summary>Application-wide state: settings, library and services.</summary>
public sealed class AppState
{
    private AppState(string appDirectory)
    {
        AppDirectory = appDirectory;
        Paths = AppPaths.Resolve(appDirectory);
        Paths.EnsureCreated();
        Store = new LibraryStore(Paths);
        Settings = Store.LoadSettings();
        Engines = new EngineManager(Paths, appDirectory);
        foreach (var game in Store.LoadGames().OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            Games.Add(new GameViewModel(game, Paths.CapturesFor(game.Id)));
        }

        Launcher = new GameLauncher(this);
    }

    public static AppState Current { get; private set; } = null!;

    public string AppDirectory { get; }

    public AppPaths Paths { get; }

    public LibraryStore Store { get; }

    public AppSettings Settings { get; }

    public EngineManager Engines { get; }

    public GameLauncher Launcher { get; }

    public ObservableCollection<GameViewModel> Games { get; } = new();

    public string GamesFolder =>
        string.IsNullOrWhiteSpace(Settings.GamesFolder) ? Paths.DefaultGamesDir : Settings.GamesFolder!;

    public static AppState Initialize()
    {
        var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        Current = new AppState(dir);
        return Current;
    }

    public void SaveLibrary() => Store.SaveGames(Games.Select(g => g.Model));

    public void SaveSettings() => Store.SaveSettings(Settings);

    public GameViewModel AddGame(Game game)
    {
        var vm = new GameViewModel(game, Paths.CapturesFor(game.Id));
        // Keep alphabetical order.
        var index = 0;
        while (index < Games.Count && string.Compare(Games[index].Title, game.Title, StringComparison.CurrentCultureIgnoreCase) < 0)
        {
            index++;
        }

        Games.Insert(index, vm);
        SaveLibrary();
        return vm;
    }

    public void RemoveGame(GameViewModel game)
    {
        Games.Remove(game);
        SaveLibrary();
        foreach (var file in new[] { Paths.ConfigFor(game.Id), Paths.MapperFor(game.Id) })
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
            }
        }
    }

    public GameViewModel? Find(string id) => Games.FirstOrDefault(g => g.Id == id);
}
