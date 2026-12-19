using System.Diagnostics;
using System.IO;
using System.Windows;
using DosBoxW11.App.Dialogs;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Library;
using DosBoxW11.Core.Metadata;
using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.App.Services;

/// <summary>User-facing workflows: adding, installing, playing and managing games.</summary>
public static class GameActions
{
    private static AppState State => AppState.Current;

    // ---- Adding games -------------------------------------------------------------------------

    public static async Task AddFolderAsync(Window owner)
    {
        var folder = Prompts.PickFolder(owner, "Choose a game folder");
        if (folder is not null)
        {
            await AddPathsAsync(owner, new[] { folder });
        }
    }

    /// <summary>Adds every game in a folder of games, without asking about each one.</summary>
    public static async Task ImportCollectionAsync(Window owner)
    {
        var folder = Prompts.PickFolder(owner, "Choose the folder that holds your games");
        if (folder is not null)
        {
            await ImportCollectionAsync(owner, folder, found: null);
        }
    }

    public static async Task ImportCollectionAsync(Window owner, string folder, IReadOnlyList<CollectionEntry>? found)
    {
        IReadOnlyList<CollectionEntry> entries;
        using (var scan = Activity.Begin($"Looking for games in {Path.GetFileName(folder.TrimEnd('\\', '/'))}…", canCancel: true))
        {
            try
            {
                entries = found ?? await Task.Run(() => CollectionScanner.FindGames(folder, scan.Token), scan.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        var library = State.Games.Select(g => g.Model).ToList();
        var fresh = entries.Where(e => !CollectionScanner.IsInLibrary(e, library)).ToList();
        if (fresh.Count == 0)
        {
            await Prompts.InfoAsync("No new games found", entries.Count == 0
                ? $"No DOS games were found in '{folder}'. Games are recognised by their programs (.exe, .com, .bat), ZIP and 7z archives, CD images and floppy images."
                : $"All {entries.Count} games in '{folder}' are already in your library.");
            return;
        }

        var already = entries.Count - fresh.Count;

        // Check every game first, so the user sees what will happen to each one before anything is added.
        var items = new List<ImportReviewItem>();
        using (var check = Activity.Begin("Loading the DOS game database…", canCancel: true))
        {
            var db = await State.Info.GetDatabaseAsync();
            for (var i = 0; i < fresh.Count; i++)
            {
                if (check.Token.IsCancellationRequested)
                {
                    return;
                }

                var entry = fresh[i];
                check.Report($"Checking games {i + 1} of {fresh.Count}: {entry.Name}");
                items.Add(await Task.Run(() => Review(entry, folder, db)));
            }
        }

        var review = new ImportReviewWindow(folder, items, already, State.GamesFolder, AutoInstaller.IsSupported) { Owner = owner };
        if (review.ShowDialog() != true)
        {
            return;
        }

        var chosen = review.Selected;
        var autoInstall = review.AutoInstall;
        var added = new List<GameViewModel>();
        var skipped = new List<string>();
        var cancelled = false;
        using (var activity = Activity.Begin("Adding games…", canCancel: true))
        {
            var db = await State.Info.GetDatabaseAsync();
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < chosen.Count; i++)
            {
                if (activity.Token.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                var item = chosen[i];
                var entry = item.Entry;
                activity.Report($"Adding games {i + 1} of {chosen.Count}: {item.Title}");
                string? extracted = null;
                try
                {
                    var analysis = item.Analysis;
                    var identity = item.Identity;
                    if (entry.Kind == SourceKind.Archive)
                    {
                        // Extract, then analyse the real files.
                        var title = DosPath.ToTitle(Path.GetFileNameWithoutExtension(entry.Path));
                        extracted = NewExtractionFolder(title);
                        var target = extracted;
                        await GameImporter.ExtractArchiveAsync(entry.Path, target, null, activity.Token);
                        analysis = await Task.Run(() => GameImporter.AnalyzeFolder(target));
                        analysis.SuggestedTitle = title;
                        var folderIdentity = db is null ? IdentifyResult.None : await Task.Run(() => GameIdentifier.Identify(db, analysis));
                        if (folderIdentity.Confident is not null || identity.Confident is null)
                        {
                            identity = folderIdentity;
                        }
                    }

                    var game = analysis is null ? null : CollectionScanner.CreateAutomatically(analysis, identity, State.GamesFolder, reserved);
                    if (game is null)
                    {
                        skipped.Add(item.Title);
                        TryDeleteFolder(extracted);
                        continue;
                    }

                    if (extracted is not null && game.Status == GameStatus.Ready)
                    {
                        MoveExtractedGame(game, extracted, reserved);
                    }

                    game.SourcePath = entry.Path; // the archive, not the extracted copy

                    added.Add(State.AddGame(game));
                }
                catch (OperationCanceledException)
                {
                    TryDeleteFolder(extracted);
                    cancelled = true;
                    break;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or GameArchiveException)
                {
                    TryDeleteFolder(extracted);
                    skipped.Add($"{item.Title} ({ex.Message})");
                }
            }
        }

        if (added.Count > 0)
        {
            MainWindow.Instance?.ShowLibrary();
        }

        var toInstall = added.Where(g => g.NeedsInstall).ToList();
        var message = (added.Count == 1 ? "Added 1 game" : $"Added {added.Count} games") + (cancelled ? " before you stopped." : ".");
        if (toInstall.Count > 0)
        {
            message += autoInstall
                ? $"\n\n{toInstall.Count} game(s) are now being installed automatically, one at a time. Follow the progress at the top right. Any game that can't be installed this way is marked MANUAL INSTALL."
                : $"\n\n{toInstall.Count} game(s) still need installing. They are marked with an orange NEEDS INSTALL badge: open one and click INSTALL.";
        }

        if (skipped.Count > 0)
        {
            message += "\n\nNot added (no DOS program or installer found):\n• " + string.Join("\n• ", skipped.Take(15)) + (skipped.Count > 15 ? $"\n…and {skipped.Count - 15} more" : string.Empty);
        }

        await Prompts.InfoAsync("Games added", message);
        if (State.Settings.DownloadGameInfo)
        {
            _ = DownloadInfoForAsync(added);
        }

        if (autoInstall && toInstall.Count > 0)
        {
            _ = AutoInstaller.InstallAsync(toInstall);
        }
    }

    /// <summary>Analyses and identifies one game found in a folder of games, without changing anything.</summary>
    private static ImportReviewItem Review(CollectionEntry entry, string root, DosGameDatabase? db)
    {
        try
        {
            var analysis = entry.Kind == SourceKind.Archive ? GameImporter.AnalyzeArchive(entry.Path) : GameImporter.Analyze(entry.Path);
            var identity = db is null ? IdentifyResult.None : GameIdentifier.Identify(db, analysis);
            return new ImportReviewItem(entry, root, analysis, identity, CollectionScanner.Predict(analysis, identity));
        }
        catch (Exception ex)
        {
            // A damaged archive or image must not stop the whole folder from being checked.
            return new ImportReviewItem(entry, root, null, IdentifyResult.None, ImportOutcome.NoProgram, ex.Message);
        }
    }

    /// <summary>Downloads artwork and descriptions for several games, one after another, showing progress.</summary>
    private static async Task DownloadInfoForAsync(IReadOnlyList<GameViewModel> games)
    {
        var todo = games.Where(g => g.Model.DatabaseName is not null).ToList();
        if (todo.Count == 0)
        {
            return;
        }

        var done = 0;
        using var activity = Activity.Begin("Downloading cover art…", canCancel: true);
        for (var i = 0; i < todo.Count && !activity.Token.IsCancellationRequested; i++)
        {
            activity.Report($"Downloading cover art {i + 1} of {todo.Count}: {todo[i].Title}");
            try
            {
                if (await State.Info.DownloadInfoAsync(todo[i], replaceArt: false, activity.Token) is not null)
                {
                    done++;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine(ex);
            }
        }

        if (done > 0)
        {
            MainWindow.Instance?.ShowToast(done == 1 ? "Downloaded cover art and details for 1 game." : $"Downloaded cover art and details for {done} games.");
        }
    }

    public static async Task AddFilesAsync(Window owner)
    {
        var files = Prompts.PickFiles(owner, "Choose a game (ZIP or 7z archive, CD image or floppy image)", Prompts.GameFileFilter, multiple: true);
        if (files.Length > 0)
        {
            await AddPathsAsync(owner, files);
        }
    }

    public static async Task AddPathsAsync(Window owner, IEnumerable<string> paths)
    {
        var list = paths.ToList();

        // A .bin next to a selected .cue is part of the same disc; floppy sets are grouped by the analyser.
        var cueStems = list.Where(p => Path.GetExtension(p).ToLowerInvariant() is ".cue" or ".ins")
            .Select(p => Path.Combine(Path.GetDirectoryName(p) ?? string.Empty, Path.GetFileNameWithoutExtension(p)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var handledFloppies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in list)
        {
            // A folder that holds many games is imported as a whole.
            if (Directory.Exists(path) && await FindCollectionAsync(path) is { } games)
            {
                await ImportCollectionAsync(owner, path, games);
                continue;
            }

            if (Path.GetExtension(path).ToLowerInvariant() is ".bin" or ".gog"
                && cueStems.Contains(Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, Path.GetFileNameWithoutExtension(path))))
            {
                continue;
            }

            if (handledFloppies.Contains(path))
            {
                continue;
            }

            var added = await AddOneAsync(owner, path);
            if (added?.Model.InstallImages is { Count: > 0 } images)
            {
                handledFloppies.UnionWith(images);
            }

            if (added?.Model.FloppyImages is { Count: > 0 } floppies)
            {
                handledFloppies.UnionWith(floppies);
            }
        }
    }

    /// <summary>The games in <paramref name="folder"/> when it is a folder of several games, otherwise null.</summary>
    private static async Task<IReadOnlyList<CollectionEntry>?> FindCollectionAsync(string folder)
    {
        using var activity = Activity.Begin($"Looking at {Path.GetFileName(folder.TrimEnd('\\', '/'))}…", canCancel: true);
        try
        {
            return await Task.Run(
                () =>
                {
                    if (CollectionScanner.LooksLikeGame(folder))
                    {
                        return null;
                    }

                    var games = CollectionScanner.FindGames(folder, activity.Token);
                    return games.Count >= 2 ? games : null;
                },
                activity.Token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Adds a game from the repository: the usual Add game window opens (where it can also be copied into the
    /// games folder or installed), and the cover art and details already downloaded are kept.
    /// </summary>
    public static async Task<GameViewModel?> AddFromRepositoryAsync(Window owner, RepositoryItemViewModel item)
    {
        if (!File.Exists(item.Model.Path) && !Directory.Exists(item.Model.Path))
        {
            await Prompts.InfoAsync("Game not found", $"'{item.Model.Path}' is no longer there. Refresh the repository to update the list.");
            return null;
        }

        if (item.InLibrary && !await Prompts.ConfirmAsync(
                "Already in your library",
                $"You already have '{item.LibraryGame?.Title ?? item.Title}' in your library"
                + (item.IsInstalled ? ", installed and ready to play." : ".")
                + "\n\nAdd this copy too? It would be a second copy of the same game.",
                "Add it again"))
        {
            return null;
        }

        var vm = await AddOneAsync(owner, item.Model.Path, item.Model);
        State.Repository.UpdateInLibrary();
        return vm;
    }

    private static async Task<GameViewModel?> AddOneAsync(Window owner, string path, RepositoryItem? from = null)
    {
        var kind = GameImporter.Classify(path);
        if (kind is null)
        {
            MainWindow.Instance?.ShowToast($"'{Path.GetFileName(path)}' is not a supported game file.");
            return null;
        }

        ImportAnalysis analysis;
        string? extractedTo = null;
        try
        {
            if (kind == SourceKind.Archive)
            {
                extractedTo = NewExtractionFolder(DosPath.ToTitle(Path.GetFileNameWithoutExtension(path)));
                var target = extractedTo;
                await ProgressWindow.RunAsync(owner, "Extracting " + Path.GetFileName(path), async (progress, ct) =>
                {
                    await GameImporter.ExtractArchiveAsync(path, target, new Progress<double>(f => progress.Report((f, $"Extracting… {f:P0}"))), ct);
                    return true;
                });
                analysis = GameImporter.AnalyzeFolder(extractedTo);
                analysis.SuggestedTitle = DosPath.ToTitle(Path.GetFileNameWithoutExtension(path));
            }
            else
            {
                analysis = await Task.Run(() => GameImporter.Analyze(path));
            }
        }
        catch (OperationCanceledException)
        {
            TryDeleteFolder(extractedTo);
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or GameArchiveException)
        {
            TryDeleteFolder(extractedTo);
            await Prompts.InfoAsync("Could not read the game", ex.Message);
            return null;
        }

        var (db, identity) = await IdentifyForAddAsync(owner, analysis);
        var dialog = new AddGameWindow(analysis, alreadyInLibraryFolder: extractedTo is not null, db, identity) { Owner = owner };
        if (dialog.ShowDialog() != true || dialog.Result is null)
        {
            TryDeleteFolder(extractedTo);
            return null;
        }

        var game = dialog.Result;
        if (from is not null)
        {
            ApplyRepositoryInfo(game, from);
        }

        if (extractedTo is not null && game.Status == GameStatus.Ready)
        {
            MoveExtractedGame(game, extractedTo);
        }

        game.SourcePath = path; // the archive or folder it came from, not the extracted copy

        if (dialog.CopyIntoGamesFolder && game.Status == GameStatus.Ready && Directory.Exists(game.GameFolder))
        {
            var source = game.GameFolder;
            var target = DosPath.UniqueFolder(State.GamesFolder, DosPath.SafeFolderName(game.Title));
            try
            {
                await ProgressWindow.RunAsync(owner, "Copying " + game.Title, (progress, ct) => CopyFolderAsync(source, target, progress, ct));
                game.GameFolder = target;
                game.CdImages = game.CdImages.Select(p => Remap(p, source, target)).ToList();
                game.FloppyImages = game.FloppyImages.Select(p => Remap(p, source, target)).ToList();
                if (game.CoverImage is not null)
                {
                    game.CoverImage = Remap(game.CoverImage, source, target);
                }

                if (game.CustomAutoexec is not null)
                {
                    game.CustomAutoexec = game.CustomAutoexec.Select(l => l.Replace(source, target, StringComparison.OrdinalIgnoreCase)).ToList();
                }
            }
            catch (OperationCanceledException)
            {
                TryDeleteFolder(target);
                return null;
            }
        }

        var vm = State.AddGame(game);
        MainWindow.Instance?.ShowLibrary(vm);
        MainWindow.Instance?.ShowToast($"{game.Title} was added to your library.");
        if (State.Settings.DownloadGameInfo && game.DatabaseName is not null && game.InfoCheckedUtc is null)
        {
            _ = DownloadInfoInBackgroundAsync(vm);
        }

        if (game.Status == GameStatus.NeedsInstall && dialog.InstallNow)
        {
            await InstallAsync(owner, vm);
        }

        return vm;
    }

    /// <summary>Copies the artwork and details found for a repository game into the new library game.</summary>
    private static void ApplyRepositoryInfo(Game game, RepositoryItem from)
    {
        if (game.DatabaseName is null || game.DatabaseName == from.DatabaseName)
        {
            game.DatabaseName ??= from.DatabaseName;
            game.Year ??= from.Year;
            game.Genre ??= from.Genre;
            game.Developer ??= from.Developer;
            game.Publisher ??= from.Publisher;
            game.Description ??= from.Description;
            game.InfoUrl ??= from.InfoUrl;
            if (from.CoverImage is { } cover && File.Exists(cover) && (game.CoverImage is null || !File.Exists(game.CoverImage)))
            {
                game.CoverImage = StoreImage(cover, game.Id, "cover");
            }

            if (from.HeroImage is { } hero && File.Exists(hero) && game.HeroImage is null)
            {
                game.HeroImage = StoreImage(hero, game.Id, "hero");
            }

            if (from.InfoCheckedUtc is not null && (from.CoverImage is not null || from.Description is not null))
            {
                game.InfoCheckedUtc = from.InfoCheckedUtc; // nothing more to download
            }
        }
    }

    /// <summary>Loads the game database (showing progress only when it is not ready yet) and identifies the game.</summary>
    private static async Task<(DosGameDatabase? Db, IdentifyResult Identity)> IdentifyForAddAsync(Window owner, ImportAnalysis analysis)
    {
        try
        {
            if (State.Info.IsDatabaseReady)
            {
                return (await State.Info.GetDatabaseAsync(), await State.Info.IdentifyAsync(analysis));
            }

            return await ProgressWindow.RunAsync(owner, "Identifying the game…", async (progress, ct) =>
            {
                progress.Report((0, "Loading the DOS game database…"));
                var db = await State.Info.GetDatabaseAsync().WaitAsync(ct);
                progress.Report((0, "Looking for a match…"));
                var identity = db is null ? IdentifyResult.None : await State.Info.IdentifyAsync(analysis).WaitAsync(ct);
                return (db, identity);
            });
        }
        catch (OperationCanceledException)
        {
            return (null, IdentifyResult.None);
        }
    }

    private static async Task DownloadInfoInBackgroundAsync(GameViewModel vm)
    {
        using var activity = Activity.Begin($"Downloading cover art for {vm.Title}…", canCancel: true);
        try
        {
            var found = await State.Info.DownloadInfoAsync(vm, replaceArt: false, activity.Token);
            if (found is not null)
            {
                MainWindow.Instance?.ShowToast($"Downloaded {found} for {vm.Title}.");
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
        }
    }

    /// <summary>Lets the user identify a game in the library and downloads its artwork and description.</summary>
    public static async Task IdentifyAsync(Window owner, GameViewModel vm)
    {
        DosGameDatabase? db;
        IdentifyResult result;
        try
        {
            (db, result) = await ProgressWindow.RunAsync(owner, "Identifying " + vm.Title, async (progress, ct) =>
            {
                progress.Report((0, "Loading the DOS game database…"));
                var d = await State.Info.GetDatabaseAsync().WaitAsync(ct);
                progress.Report((0, "Looking for a match…"));
                return (d, d is null ? IdentifyResult.None : await State.Info.IdentifyAsync(vm).WaitAsync(ct));
            });
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (db is null)
        {
            await Prompts.InfoAsync("Game database not available", "The DOS game database could not be loaded. Check your internet connection and try again.");
            return;
        }

        var dialog = new IdentifyGameWindow(db, result.Matches, vm.Title, showDownloadOption: true) { Owner = owner };
        if (dialog.ShowDialog() != true || dialog.Selected is not { } match)
        {
            return;
        }

        GameIdentifier.Apply(vm.Model, match);
        vm.Model.Description = null;
        vm.Model.InfoUrl = null;
        State.SaveLibrary();
        vm.Refresh();
        State.SortGames();

        if (!dialog.DownloadInfo)
        {
            return;
        }

        string? found;
        try
        {
            found = await ProgressWindow.RunAsync(owner, "Downloading information for " + vm.Title, async (progress, ct) =>
            {
                progress.Report((0, "Downloading cover art and description…"));
                return await State.Info.DownloadInfoAsync(vm, replaceArt: true, ct);
            });
        }
        catch (OperationCanceledException)
        {
            return;
        }

        MainWindow.Instance?.ShowToast(found is null
            ? $"No artwork or description was found online for {vm.Title}."
            : $"Downloaded {found} for {vm.Title}.");
    }

    /// <summary>A new, empty folder in the Installers folder to extract an archive into.</summary>
    private static string NewExtractionFolder(string title)
    {
        Directory.CreateDirectory(State.InstallersFolder);
        return DosPath.UniqueFolder(State.InstallersFolder, DosPath.SafeFolderName(title));
    }

    /// <summary>
    /// Moves an extracted game that is ready to play from the Installers folder into the games folder.
    /// Games that need installing keep their installer files apart, so the folder they are installed to
    /// holds only the game.
    /// </summary>
    private static void MoveExtractedGame(Game game, string extracted, HashSet<string>? reserved = null)
    {
        if (!string.Equals(game.GameFolder, extracted, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(extracted))
        {
            return;
        }

        var target = DosPath.UniqueFolder(State.GamesFolder, DosPath.SafeFolderName(game.Title));
        var n = 2;
        while (reserved is not null && !reserved.Add(target))
        {
            target = DosPath.UniqueFolder(State.GamesFolder, DosPath.SafeFolderName(game.Title) + $" ({n++})");
        }

        try
        {
            Directory.CreateDirectory(State.GamesFolder);
            Directory.Move(extracted, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine(ex);
            return; // it still works from where it is
        }

        game.GameFolder = target;
        game.CdImages = game.CdImages.Select(p => Remap(p, extracted, target)).ToList();
        game.FloppyImages = game.FloppyImages.Select(p => Remap(p, extracted, target)).ToList();
        game.InstallImages = game.InstallImages.Select(p => Remap(p, extracted, target)).ToList();
        game.CdFolder = game.CdFolder is null ? null : Remap(game.CdFolder, extracted, target);
        game.InstallSourceFolder = game.InstallSourceFolder is null ? null : Remap(game.InstallSourceFolder, extracted, target);
        game.CoverImage = game.CoverImage is null ? null : Remap(game.CoverImage, extracted, target);
        if (game.CustomAutoexec is not null)
        {
            game.CustomAutoexec = game.CustomAutoexec.Select(l => l.Replace(extracted, target, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        try
        {
            if (Directory.Exists(State.InstallersFolder) && !Directory.EnumerateFileSystemEntries(State.InstallersFolder).Any())
            {
                Directory.Delete(State.InstallersFolder);
            }
        }
        catch (IOException)
        {
        }
    }

    private static string Remap(string path, string from, string to) =>
        path.StartsWith(from, StringComparison.OrdinalIgnoreCase) ? to + path[from.Length..] : path;

    private static async Task<bool> CopyFolderAsync(string source, string target, IProgress<(double, string)> progress, CancellationToken ct)
    {
        await Task.Run(
            () =>
            {
                var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
                for (var i = 0; i < files.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = Path.GetRelativePath(source, files[i]);
                    var dest = Path.Combine(target, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    File.Copy(files[i], dest, overwrite: true);
                    progress.Report(((i + 1) / (double)files.Length, $"Copying {rel}"));
                }
            },
            ct);
        return true;
    }

    private static void TryDeleteFolder(string? folder)
    {
        if (folder is null)
        {
            return;
        }

        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ---- Playing ------------------------------------------------------------------------------

    public static async Task PlayAsync(Window owner, GameViewModel game)
    {
        if (State.Launcher.IsBusy)
        {
            if (State.Launcher.RunningUnattended)
            {
                await Prompts.InfoAsync("An automatic install is running",
                    $"{State.Launcher.Running?.Title} is being installed in the background. Wait for it to finish, or stop the automatic installs with the X next to the progress circle at the top right.");
                return;
            }

            State.Launcher.Focus();
            return;
        }

        if (!game.IsInstalled)
        {
            await InstallAsync(owner, game);
            return;
        }

        if (string.IsNullOrWhiteSpace(game.Model.Executable) && game.Model.CustomAutoexec is null)
        {
            if (!ChooseExecutable(owner, game))
            {
                return;
            }
        }

        await RunAsync(owner, game, LaunchMode.Play);
    }

    public static Task SetupAsync(Window owner, GameViewModel game) => RunAsync(owner, game, LaunchMode.Setup);

    public static Task DosPromptAsync(Window owner, GameViewModel game) =>
        RunAsync(owner, game, game.IsInstalled ? LaunchMode.DosPrompt : LaunchMode.Install, promptOnly: true);

    private static async Task<SessionResult?> RunAsync(Window owner, GameViewModel game, LaunchMode mode, bool promptOnly = false)
    {
        var forceEngine = mode == LaunchMode.Play && game.Model.UseForceEngine;
        if (!(forceEngine ? await EnsureForceEngineAsync(owner) : await EnsureEngineAsync(owner)))
        {
            return null;
        }

        try
        {
            if (promptOnly && mode == LaunchMode.Install)
            {
                // Open a prompt on the installation media without running the installer.
                var saved = game.Model.InstallerExecutable;
                game.Model.InstallerExecutable = null;
                try
                {
                    return await State.Launcher.RunAsync(game, LaunchMode.Install);
                }
                finally
                {
                    game.Model.InstallerExecutable = saved;
                }
            }

            return await State.Launcher.RunAsync(game, mode);
        }
        catch (EngineMissingException ex)
        {
            await Prompts.InfoAsync("DOSBox is not installed", ex.Message);
        }
        catch (ForceEngineMissingException ex)
        {
            await Prompts.InfoAsync("The Force Engine is not installed", ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            await Prompts.InfoAsync("Could not start the game", ex.Message);
        }

        return null;
    }

    // ---- Installing ---------------------------------------------------------------------------

    public static async Task InstallAsync(Window owner, GameViewModel game)
    {
        var m = game.Model;
        if (m.WindowsInstaller)
        {
            await InstallWithGogInstallerAsync(game);
            return;
        }

        var media = m.InstallMedia == InstallMediaKind.Floppy ? "floppy drive A:" : "CD-ROM drive D:";
        var ok = await Prompts.ConfirmAsync(
            $"Install {game.Title}",
            $"The game's installer will open in its own window with the installation media in {media}.\n\n" +
            "• Install to drive C: and accept the suggested folder.\n" +
            "• Choose your sound card if asked (Sound Blaster 16: address 220, IRQ 7, DMA 1; General MIDI/MPU-401: 330).\n" +
            "• When the installer finishes, exit it. DOSBox W11 will find the installed game automatically.",
            "Start installer");
        if (!ok)
        {
            return;
        }

        var result = await RunAsync(owner, game, LaunchMode.Install);
        if (result is null)
        {
            return;
        }

        await CompleteInstallAsync(owner, game);
    }

    /// <summary>Runs a GOG.com installer on Windows (with its progress window) and imports the installed game.</summary>
    private static async Task InstallWithGogInstallerAsync(GameViewModel game)
    {
        if (AutoInstaller.IsRunning)
        {
            await Prompts.InfoAsync("Automatic installs are running", "Wait until they finish, or stop them with the X next to the progress circle at the top right.");
            return;
        }

        var ok = await Prompts.ConfirmAsync(
            $"Install {game.Title}",
            "This game comes with its GOG.com installer, a Windows program. It runs on Windows (not in DOSBox) and shows its progress; you don't have to answer anything. "
            + "If Windows asks for permission, click Yes.\n\n"
            + $"The game is installed to:\n{game.Model.GameFolder}\n\nThe game's own DOSBox settings from GOG are used to play it.",
            "Install");
        if (!ok)
        {
            return;
        }

        bool? result;
        using (var activity = Activity.Begin($"Installing {game.Title}…", canCancel: true))
        {
            result = await GogInstaller.InstallAsync(game, unattended: false, activity.Token);
        }

        if (result == true)
        {
            MainWindow.Instance?.ShowToast($"{game.Title} is installed and ready to play.");
            _ = State.Info.IdentifyLibraryAsync(onlyNew: true);
        }
        else if (result == false)
        {
            await Prompts.InfoAsync($"{game.Title} was not installed", game.Model.AutoInstallNote ?? "The installation did not finish.");
        }
    }

    /// <summary>Looks for the installed game and asks the user to confirm the main program.</summary>
    public static async Task CompleteInstallAsync(Window owner, GameViewModel game)
    {
        var (best, setup, all) = GameImporter.FindInstalledGame(game.Model.GameFolder);
        if (all.Count == 0)
        {
            var retry = await Prompts.ConfirmAsync(
                "No game was found",
                "No DOS programs were found in the installation folder. The installation may not have finished.\n\nDo you want to run the installer again?",
                "Run installer again");
            if (retry)
            {
                await InstallAsync(owner, game);
            }

            return;
        }

        var picker = new ChooseExecutableWindow(game.Title, all, best?.RelativePath, setup?.RelativePath, "Installation finished",
            "Choose the program that starts the game. The best guess is already selected.", game.Model.GameFolder) { Owner = owner };
        if (picker.ShowDialog() != true || picker.SelectedExecutable is null)
        {
            return;
        }

        MarkInstalled(game, picker.SelectedExecutable, picker.SelectedSetup);
        MainWindow.Instance?.ShowToast($"{game.Title} is installed and ready to play.");
    }

    /// <summary>Records a finished installation: the game's program, and its CD for games that need it to play.</summary>
    public static void MarkInstalled(GameViewModel game, string? executable, string? setup)
    {
        game.Model.Executable = executable;
        game.Model.SetupExecutable = setup;
        game.Model.Status = GameStatus.Ready;
        game.Model.AutoInstallFailed = false;
        game.Model.AutoInstallNote = null;
        if (game.Model.InstallMedia == InstallMediaKind.CdRom && game.Model.InstallImages.Count > 0 && game.Model.CdImages.Count == 0)
        {
            game.Model.CdImages.AddRange(game.Model.InstallImages);
        }

        State.SaveLibrary();
        game.Refresh();
        State.Repository.UpdateInLibrary(); // the repository shows it as INSTALLED now
        _ = CleanUpInstallerAsync(game);
    }

    /// <summary>
    /// Deletes the installer files extracted from a ZIP or 7z game now that it is installed (the original
    /// archive is untouched). A game that keeps reading its CD while playing keeps the CD inside its folder.
    /// </summary>
    private static async Task CleanUpInstallerAsync(GameViewModel game)
    {
        var copy = game.Model;
        try
        {
            var result = await Task.Run(() => InstallerCleanup.Run(copy, State.InstallersFolder));
            if (result == InstallerCleanupResult.None)
            {
                return;
            }

            State.SaveLibrary();
            game.Refresh();
            Trace.WriteLine(result == InstallerCleanupResult.Deleted
                ? $"Deleted the installer files of {game.Title}."
                : $"{game.Title} plays from its CD: its files were kept in the game folder.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Could not delete the installer files of {game.Title}: {ex.Message}");
        }
    }

    // ---- Managing -----------------------------------------------------------------------------

    public static bool ChooseExecutable(Window owner, GameViewModel game)
    {
        var all = Directory.Exists(game.Model.GameFolder)
            ? ExecutableScanner.ScanFolder(game.Model.GameFolder, 5).ToList()
            : new List<ExecutableCandidate>();

        // Programs on a CD image can be started from drive D:.
        foreach (var image in game.Model.CdImages.Take(1))
        {
            all.AddRange(ExecutableScanner.Rank(DiscImageReader.ListFiles(image), game.Title)
                .Select(c => c with { RelativePath = "D:\\" + c.RelativePath, Score = c.Score - 40 }));
        }

        if (all.Count == 0)
        {
            _ = Prompts.InfoAsync("No programs found", "No DOS programs (.EXE, .COM, .BAT) were found in the game folder. Check the game folder in the game's settings.");
            return false;
        }

        var best = ExecutableScanner.BestGame(all);
        var picker = new ChooseExecutableWindow(game.Title, all.OrderByDescending(c => c.Score).ToList(),
            game.Model.Executable ?? best?.RelativePath, game.Model.SetupExecutable, "Choose the game program",
            "Select the program that starts the game.", game.Model.GameFolder) { Owner = owner };
        if (picker.ShowDialog() != true || picker.SelectedExecutable is null)
        {
            return false;
        }

        game.Model.Executable = picker.SelectedExecutable;
        game.Model.SetupExecutable = picker.SelectedSetup;
        State.SaveLibrary();
        game.Refresh();
        return true;
    }

    public static void EditSettings(Window owner, GameViewModel game)
    {
        var window = new GameSettingsWindow(game) { Owner = owner };
        if (window.ShowDialog() == true)
        {
            State.SaveLibrary();
            game.Refresh();
            MainWindow.Instance?.LibraryPage.RefreshView();
        }
    }

    public static void SetImage(Window owner, GameViewModel game, bool hero)
    {
        var file = Prompts.PickFile(owner, hero ? "Choose a banner image" : "Choose cover art", Prompts.ImageFilter);
        if (file is null)
        {
            return;
        }

        var stored = StoreImage(file, game.Id, hero ? "hero" : "cover");
        if (hero)
        {
            game.Model.HeroImage = stored;
        }
        else
        {
            game.Model.CoverImage = stored;
        }

        State.SaveLibrary();
        game.Refresh();
    }

    /// <summary>Copies an image into the launcher's covers folder so it survives the original being moved.</summary>
    public static string StoreImage(string file, string gameId, string kind)
    {
        Directory.CreateDirectory(State.Paths.CoversDir);
        foreach (var old in Directory.EnumerateFiles(State.Paths.CoversDir, $"{gameId}-{kind}*"))
        {
            try
            {
                File.Delete(old);
            }
            catch (IOException)
            {
            }
        }

        var target = Path.Combine(State.Paths.CoversDir, $"{gameId}-{kind}-{DateTime.UtcNow:yyyyMMddHHmmss}{Path.GetExtension(file).ToLowerInvariant()}");
        File.Copy(file, target, overwrite: true);
        return target;
    }

    public static void OpenFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    /// <summary>Opens a web page in the default browser.</summary>
    public static void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }

    public static void OpenFile(string file)
    {
        if (File.Exists(file))
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }
    }

    public static void CreateShortcut(GameViewModel game)
    {
        try
        {
            ShortcutService.CreateDesktopShortcut(game.Title, game.Id, null);
            MainWindow.Instance?.ShowToast($"A shortcut to {game.Title} was placed on your desktop.");
        }
        catch (Exception ex)
        {
            _ = Prompts.InfoAsync("Could not create the shortcut", ex.Message);
        }
    }

    /// <summary>
    /// Removes a game from the library. Deleting its files from disk is a separate choice the user has to
    /// tick; deleted files go to the Recycle Bin where Windows allows it.
    /// </summary>
    public static async Task RemoveAsync(Window owner, GameViewModel game)
    {
        if (game.IsRunning)
        {
            await Prompts.InfoAsync($"{game.Title} is running", "Close the game before removing it.");
            return;
        }

        var plan = GameRemoval.Plan(game.Model, State.Games.Select(g => g.Model), State.GamesFolder);
        var gameFiles = plan.Where(i => i.Kind == RemovalKind.GameFiles).ToList();
        var originals = plan.Where(i => i.Kind == RemovalKind.Originals).ToList();

        var panel = new System.Windows.Controls.StackPanel { MaxWidth = 520 };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "The game is removed from your library. Its files stay on disk unless you tick a box below.",
            TextWrapping = TextWrapping.Wrap,
        });

        System.Windows.Controls.CheckBox? AddChoice(string text, IReadOnlyList<RemovalItem> items)
        {
            if (items.Count == 0)
            {
                return null;
            }

            var deletable = items.Where(i => i.CanDelete).ToList();
            var box = new System.Windows.Controls.CheckBox { Content = text, IsChecked = false, Margin = new Thickness(0, 14, 0, 2), IsEnabled = deletable.Count > 0 };
            panel.Children.Add(box);
            foreach (var item in items)
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = (item.CanDelete ? "• " : "• Kept: ") + item.Path + (item.CanDelete ? string.Empty : $" ({item.KeptBecause})"),
                    Margin = new Thickness(28, 0, 0, 0),
                    FontSize = 12,
                    Opacity = 0.75,
                    TextWrapping = TextWrapping.Wrap,
                });
            }

            return box;
        }

        var deleteGame = AddChoice("Also delete the game's files from disk", gameFiles);
        var deleteOriginals = AddChoice("Also delete the original files it was installed from", originals);
        if (deleteGame is not null || deleteOriginals is not null)
        {
            panel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "Deleted files go to the Recycle Bin. Files on network drives can't go there and are deleted permanently. Saved games inside the game folder are deleted too.",
                Margin = new Thickness(0, 14, 0, 0),
                FontSize = 12,
                Opacity = 0.75,
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var dialog = new Wpf.Ui.Controls.MessageBox
        {
            Title = $"Remove {game.Title}?",
            Content = panel,
            PrimaryButtonText = "Remove",
            CloseButtonText = "Cancel",
            PrimaryButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Primary,
        };

        void Update(object? s, RoutedEventArgs e)
        {
            var deleting = deleteGame?.IsChecked == true || deleteOriginals?.IsChecked == true;
            dialog.PrimaryButtonText = deleting ? "Remove and delete files" : "Remove";
            dialog.PrimaryButtonAppearance = deleting ? Wpf.Ui.Controls.ControlAppearance.Danger : Wpf.Ui.Controls.ControlAppearance.Primary;
        }

        foreach (var box in new[] { deleteGame, deleteOriginals })
        {
            if (box is not null)
            {
                box.Checked += Update;
                box.Unchecked += Update;
            }
        }

        if (await dialog.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary)
        {
            return;
        }

        var toDelete = new List<RemovalItem>();
        if (deleteGame?.IsChecked == true)
        {
            toDelete.AddRange(gameFiles.Where(i => i.CanDelete));
        }

        if (deleteOriginals?.IsChecked == true)
        {
            toDelete.AddRange(originals.Where(i => i.CanDelete));
        }

        State.RemoveGame(game);
        MainWindow.Instance?.ShowLibrary();
        MainWindow.Instance?.LibraryPage.Select(null);

        var failed = await DeleteFilesAsync(toDelete, game.Title);
        if (failed.Count > 0)
        {
            await Prompts.InfoAsync("Some files were not deleted", "These could not be deleted:\n• " + string.Join("\n• ", failed));
        }

        MainWindow.Instance?.ShowToast(toDelete.Count > 0 && failed.Count == 0
            ? $"{game.Title} was removed and its files were deleted."
            : $"{game.Title} was removed from your library.");
    }

    /// <summary>
    /// Removes the games ticked in the library list. Deleting their files is opt-in (unticked boxes) and is
    /// confirmed once more with the list of paths. Returns false when the user cancelled.
    /// </summary>
    public static async Task<bool> RemoveManyAsync(IReadOnlyList<GameViewModel> games)
    {
        var chosen = games.Where(g => !g.IsRunning).ToList();
        if (chosen.Count == 0)
        {
            return false;
        }

        var panel = new System.Windows.Controls.StackPanel { MaxWidth = 520 };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "These games are removed from your library:\n• " + string.Join("\n• ", chosen.Take(10).Select(g => g.Title))
                   + (chosen.Count > 10 ? $"\n…and {chosen.Count - 10} more" : string.Empty)
                   + "\n\nTheir files stay on disk unless you tick a box below.",
            TextWrapping = TextWrapping.Wrap,
        });
        var deleteGameBox = new System.Windows.Controls.CheckBox { Content = "Also delete the games' files from disk", Margin = new Thickness(0, 14, 0, 0) };
        var deleteOriginalsBox = new System.Windows.Controls.CheckBox { Content = "Also delete the original files they were installed from", Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(deleteGameBox);
        panel.Children.Add(deleteOriginalsBox);
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = "Deleted files go to the Recycle Bin; files on network drives are deleted permanently. Folders and images other games still use are never deleted. You will see the list of files before anything is deleted.",
            Margin = new Thickness(0, 10, 0, 0),
            FontSize = 12,
            Opacity = 0.75,
            TextWrapping = TextWrapping.Wrap,
        });

        var dialog = new Wpf.Ui.Controls.MessageBox
        {
            Title = chosen.Count == 1 ? "Delete 1 game?" : $"Delete {chosen.Count} games?",
            Content = panel,
            PrimaryButtonText = "Remove from library",
            CloseButtonText = "Cancel",
            PrimaryButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Primary,
        };
        void Update(object? s, RoutedEventArgs e)
        {
            var deleting = deleteGameBox.IsChecked == true || deleteOriginalsBox.IsChecked == true;
            dialog.PrimaryButtonText = deleting ? "Remove and delete files" : "Remove from library";
            dialog.PrimaryButtonAppearance = deleting ? Wpf.Ui.Controls.ControlAppearance.Danger : Wpf.Ui.Controls.ControlAppearance.Primary;
        }

        foreach (var box in new[] { deleteGameBox, deleteOriginalsBox })
        {
            box.Checked += Update;
            box.Unchecked += Update;
        }

        if (await dialog.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary)
        {
            return false;
        }

        var deleteGameFiles = deleteGameBox.IsChecked == true;
        var deleteOriginals = deleteOriginalsBox.IsChecked == true;
        var toDelete = new List<RemovalItem>();
        var kept = new List<RemovalItem>();
        if (deleteGameFiles || deleteOriginals)
        {
            var chosenIds = chosen.Select(g => g.Id).ToHashSet();
            var remaining = State.Games.Where(g => !chosenIds.Contains(g.Id)).Select(g => g.Model).ToList();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in chosen)
            {
                foreach (var item in GameRemoval.Plan(g.Model, remaining.Append(g.Model), State.GamesFolder))
                {
                    var wanted = item.Kind == RemovalKind.GameFiles ? deleteGameFiles : deleteOriginals;
                    if (!wanted || !seen.Add(item.Path))
                    {
                        continue;
                    }

                    (item.CanDelete ? toDelete : kept).Add(item);
                }
            }

            // A folder that is deleted anyway covers what is inside it.
            toDelete = toDelete.Where(i => !toDelete.Any(f => f.IsFolder && !ReferenceEquals(f, i) && GameRemoval.IsInside(i.Path, f.Path))).ToList();

            if (toDelete.Count > 0)
            {
                var list = string.Join("\n• ", toDelete.Take(12).Select(i => i.Path)) + (toDelete.Count > 12 ? $"\n…and {toDelete.Count - 12} more" : string.Empty);
                var keptText = kept.Count == 0 ? string.Empty
                    : "\n\nKept (still needed):\n• " + string.Join("\n• ", kept.Take(6).Select(i => $"{i.Path} ({i.KeptBecause})")) + (kept.Count > 6 ? $"\n…and {kept.Count - 6} more" : string.Empty);
                if (!await Prompts.ConfirmAsync(
                        $"Delete the files of {chosen.Count} game(s)?",
                        $"These will be deleted (to the Recycle Bin where possible):\n• {list}{keptText}",
                        "Delete files"))
                {
                    return false;
                }
            }
        }

        foreach (var g in chosen)
        {
            State.RemoveGame(g);
        }

        MainWindow.Instance?.ShowLibrary();
        MainWindow.Instance?.LibraryPage.Select(null);
        var failed = await DeleteFilesAsync(toDelete, chosen.Count == 1 ? chosen[0].Title : $"{chosen.Count} games");
        if (failed.Count > 0)
        {
            await Prompts.InfoAsync("Some files were not deleted", "These could not be deleted:\n• " + string.Join("\n• ", failed.Take(15)));
        }

        MainWindow.Instance?.ShowToast((chosen.Count == 1 ? "Removed 1 game" : $"Removed {chosen.Count} games")
            + (toDelete.Count > 0 && failed.Count == 0 ? " and deleted their files." : " from your library."));
        return true;
    }

    /// <summary>
    /// Deletes games of the repository from the repository folder (to the Recycle Bin), after asking. Games of
    /// the library that play from those files are named in the question, since they would stop working.
    /// </summary>
    public static async Task<bool> DeleteFromRepositoryAsync(IReadOnlyList<RepositoryItemViewModel> versions)
    {
        var files = versions
            .SelectMany(v => Repository.FilesOf(v.Model))
            .DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0)
        {
            await Prompts.InfoAsync("Nothing to delete", "The files of this game are no longer in the repository folder.");
            State.Repository.Remove(versions);
            return true;
        }

        bool Inside(string? path) => path is not null && files.Any(f =>
            string.Equals(path.TrimEnd('\\', '/'), f.Path, StringComparison.OrdinalIgnoreCase)
            || (f.IsFolder && path.StartsWith(f.Path.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        var users = State.Games
            .Where(g => Inside(g.Model.GameFolder) || Inside(g.Model.InstallSourceFolder) || Inside(g.Model.CdFolder)
                || g.Model.CdImages.Any(Inside) || g.Model.FloppyImages.Any(Inside) || g.Model.InstallImages.Any(Inside))
            .Select(g => g.Title)
            .ToList();

        var what = versions.Count == 1 ? $"'{versions[0].Title}'" : $"{versions.Count} versions of '{versions[0].Title}'";
        var message = $"Delete {what} from the repository folder? These go to the Recycle Bin:\n\n• "
            + string.Join("\n• ", files.Take(12).Select(f => f.Path))
            + (files.Count > 12 ? $"\n…and {files.Count - 12} more" : string.Empty);
        if (users.Count > 0)
        {
            message += "\n\nWarning: these games of your library play from these files and will stop working:\n• " + string.Join("\n• ", users.Take(8));
        }

        if (!await Prompts.ConfirmAsync("Delete from the repository folder", message, "Delete", danger: true))
        {
            return false;
        }

        var failed = await DeleteFilesAsync(files.Select(f => new RemovalItem(f.Path, f.IsFolder, RemovalKind.Originals, null)).ToList(), versions[0].Title);
        State.Repository.Remove(versions.Where(v => !File.Exists(v.Model.Path) && !Directory.Exists(v.Model.Path)));
        if (failed.Count > 0)
        {
            await Prompts.InfoAsync("Some files were not deleted", string.Join("\n", failed.Take(10)));
        }
        else
        {
            MainWindow.Instance?.ShowToast(versions.Count == 1 ? $"{versions[0].Title} was deleted from the repository folder." : $"{versions.Count} versions of {versions[0].Title} were deleted from the repository folder.");
        }

        return failed.Count == 0;
    }

    /// <summary>Deletes files and folders to the Recycle Bin where Windows allows it. Returns what could not be deleted.</summary>
    private static async Task<List<string>> DeleteFilesAsync(IReadOnlyList<RemovalItem> items, string what)
    {
        var failed = new List<string>();
        if (items.Count == 0)
        {
            return failed;
        }

        using var activity = Activity.Begin($"Deleting the files of {what}…");
        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                try
                {
                    if (item.IsFolder)
                    {
                        if (Directory.Exists(item.Path))
                        {
                            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(item.Path,
                                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                        }
                    }
                    else if (File.Exists(item.Path))
                    {
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(item.Path,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or System.Security.SecurityException)
                {
                    failed.Add($"{item.Path} ({ex.Message})");
                }
            }
        });
        return failed;
    }

    // ---- Engine -------------------------------------------------------------------------------

    /// <summary>Makes sure an engine is available, offering to download DOSBox Staging if not.</summary>
    public static async Task<bool> EnsureEngineAsync(Window owner)
    {
        if (State.Engines.Resolve(State.Settings) is not null)
        {
            return true;
        }

        var ok = await Prompts.ConfirmAsync(
            "DOSBox is needed to play",
            "DOSBox W11 uses DOSBox Staging (free, open source) to run your games. It is about 40 MB.\n\nDownload and install it now?",
            "Download DOSBox Staging");
        return ok && await DownloadEngineAsync(owner);
    }

    public static async Task<bool> DownloadEngineAsync(Window owner)
    {
        try
        {
            var exe = await ProgressWindow.RunAsync(owner, "Installing DOSBox Staging", (progress, ct) => State.Engines.DownloadStagingAsync(progress, ct));
            State.Settings.EnginePath = exe;
            State.Settings.EngineKindOverride = null;
            State.SaveSettings();
            MainWindow.Instance?.ShowToast("DOSBox Staging is installed. You're ready to play!");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            await Prompts.InfoAsync(
                "Download failed",
                ex.Message + "\n\nYou can also download DOSBox Staging yourself from dosbox-staging.org and choose dosbox.exe in Settings.");
            return false;
        }
    }

    // ---- The Force Engine (STAR WARS: Dark Forces in 4K) ----------------------------------------

    /// <summary>Makes sure The Force Engine is available, offering to download it if not.</summary>
    public static async Task<bool> EnsureForceEngineAsync(Window owner)
    {
        if (State.Engines.ResolveForceEngine(State.Settings) is not null)
        {
            return true;
        }

        var ok = await Prompts.ConfirmAsync(
            "The Force Engine is needed",
            "This game is set to play with The Force Engine (free, open source), which runs Dark Forces natively in 4K. " +
            "It is about 30 MB and is installed in DOSBox W11's own folder.\n\nDownload and install it now?",
            "Download The Force Engine");
        return ok && await DownloadForceEngineAsync(owner);
    }

    public static async Task<bool> DownloadForceEngineAsync(Window owner)
    {
        try
        {
            var exe = await ProgressWindow.RunAsync(owner, "Installing The Force Engine", (progress, ct) => State.Engines.DownloadForceEngineAsync(progress, ct));
            State.Settings.ForceEnginePath = null;
            State.SaveSettings();
            MainWindow.Instance?.ShowToast($"{EngineManager.ForceEngineDisplayName(exe)} is installed.");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            var open = await Prompts.ConfirmAsync(
                "Download failed",
                ex.Message + "\n\nYou can download The Force Engine yourself from its website, extract it anywhere and choose TheForceEngine.exe in Settings.",
                "Open the download page");
            if (open)
            {
                OpenUrl(ForceEngine.DownloadsPage);
            }

            return false;
        }
    }

    /// <summary>Plays the game with The Force Engine (true) or DOSBox (false).</summary>
    public static void SetUseForceEngine(GameViewModel game, bool use)
    {
        game.Model.UseForceEngine = use;
        State.SaveLibrary();
        game.Refresh();
    }

    /// <summary>Installs DarkForcesHD-pack.zip into the game's data folder and switches the game to The Force Engine.</summary>
    public static async Task InstallHdPackAsync(Window owner, GameViewModel game)
    {
        var data = ForceEngine.FindDataFolder(game.Model);
        if (data is null)
        {
            await Prompts.InfoAsync("Dark Forces not found", "DARK.GOB was not found in this game's folder.");
            return;
        }

        var file = Prompts.PickFile(owner, "Choose the Dark Forces HD pack", "Dark Forces HD pack|*.zip;enhanced.gob|All files|*.*");
        if (file is null)
        {
            return;
        }

        try
        {
            var installed = await ProgressWindow.RunAsync(owner, "Installing the HD pack", async (progress, ct) =>
            {
                progress.Report((0.1, "Copying HD textures and sprites into the game folder…"));
                var result = await Task.Run(() => ForceEngine.InstallHdPack(file, data), ct);
                progress.Report((1, "Done."));
                return result;
            });
            SetUseForceEngine(game, true);
            MainWindow.Instance?.ShowToast($"Installed {installed}. {game.Title} now plays with The Force Engine.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await Prompts.InfoAsync("Could not install the HD pack", ex.Message);
        }
    }

    /// <summary>Deletes the HD pack from the game's data folder (the game's own files stay).</summary>
    public static async Task RemoveHdPackAsync(GameViewModel game)
    {
        var data = ForceEngine.FindDataFolder(game.Model);
        if (data is null || !await Prompts.ConfirmAsync(
                "Remove the HD pack?",
                $"enhanced.gob and Mods\\DarkForcesHD will be deleted from\n{data}\n\nThe game's own files are not touched. The Force Engine then shows the original textures.",
                "Remove",
                danger: true))
        {
            return;
        }

        try
        {
            ForceEngine.RemoveHdPack(data);
            game.Refresh();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Prompts.InfoAsync("Could not remove the HD pack", ex.Message);
        }
    }
}
