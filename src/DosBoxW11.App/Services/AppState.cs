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
        var games = Store.LoadGames();
        if (Settings.Upgrade(games))
        {
            Store.SaveSettings(Settings);
            Store.SaveGames(games);
        }

        foreach (var game in games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            Games.Add(new GameViewModel(game, Paths.CapturesFor(game.Id)));
        }

        Launcher = new GameLauncher(this);
        Info = new GameInfoService(this);
        Repository = new RepositoryService(this);
    }

    public static AppState Current { get; private set; } = null!;

    public string AppDirectory { get; }

    public AppPaths Paths { get; }

    public LibraryStore Store { get; }

    public AppSettings Settings { get; }

    public EngineManager Engines { get; }

    public GameLauncher Launcher { get; }

    /// <summary>Game identification and artwork / description downloads.</summary>
    public GameInfoService Info { get; }

    /// <summary>The games in the repository folder (Repository tab).</summary>
    public RepositoryService Repository { get; }

    public ObservableCollection<GameViewModel> Games { get; } = new();

    public string GamesFolder =>
        string.IsNullOrWhiteSpace(Settings.GamesFolder) ? Paths.DefaultGamesDir : Settings.GamesFolder!;

    /// <summary>
    /// Where ZIP and 7z games are extracted. A game that is ready to play is then moved into the games folder;
    /// the files of a game that needs installing stay here, apart from the folder the game is installed to.
    /// </summary>
    public string InstallersFolder => Path.Combine(GamesFolder, "Installers");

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

    /// <summary>Restores alphabetical order after titles changed.</summary>
    public void SortGames()
    {
        var sorted = Games.OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            var current = Games.IndexOf(sorted[i]);
            if (current != i)
            {
                Games.Move(current, i);
            }
        }
    }
}
