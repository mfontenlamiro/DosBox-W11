using System.Diagnostics;
using System.IO;
using System.Windows;
using DosBoxW11.App.Dialogs;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using DosBoxW11.Core.Engine;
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

    public static async Task AddFilesAsync(Window owner)
    {
        var files = Prompts.PickFiles(owner, "Choose a game (ZIP, CD image or floppy image)", Prompts.GameFileFilter, multiple: true);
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

    private static async Task<GameViewModel?> AddOneAsync(Window owner, string path)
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
                Directory.CreateDirectory(State.GamesFolder);
                extractedTo = DosPath.UniqueFolder(State.GamesFolder, DosPath.SafeFolderName(DosPath.ToTitle(Path.GetFileNameWithoutExtension(path))));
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
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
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
        if (State.Settings.DownloadGameInfo && game.DatabaseName is not null)
        {
            _ = DownloadInfoInBackgroundAsync(vm);
        }

        if (game.Status == GameStatus.NeedsInstall && dialog.InstallNow)
        {
            await InstallAsync(owner, vm);
        }

        return vm;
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
        try
        {
            var found = await State.Info.DownloadInfoAsync(vm, replaceArt: false);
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
        if (!await EnsureEngineAsync(owner))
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

        game.Model.Executable = picker.SelectedExecutable;
        game.Model.SetupExecutable = picker.SelectedSetup;
        game.Model.Status = GameStatus.Ready;
        if (game.Model.InstallMedia == InstallMediaKind.CdRom && game.Model.InstallImages.Count > 0 && game.Model.CdImages.Count == 0)
        {
            game.Model.CdImages.AddRange(game.Model.InstallImages);
        }

        State.SaveLibrary();
        game.Refresh();
        MainWindow.Instance?.ShowToast($"{game.Title} is installed and ready to play.");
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

    public static async Task RemoveAsync(Window owner, GameViewModel game)
    {
        var managed = IsInside(game.Model.GameFolder, State.GamesFolder);
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = $"Remove {game.Title}?",
            Content = managed
                ? "The game will be removed from your library. Its files are in your DOSBox W11 games folder; you can delete them too (saved games included)."
                : "The game will be removed from your library. Its files on disk are not touched.",
            PrimaryButtonText = "Remove",
            SecondaryButtonText = managed ? "Remove and delete files" : string.Empty,
            IsSecondaryButtonEnabled = managed,
            CloseButtonText = "Cancel",
            PrimaryButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Primary,
            SecondaryButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Danger,
        };
        var result = await box.ShowDialogAsync();
        if (result == Wpf.Ui.Controls.MessageBoxResult.None)
        {
            return;
        }

        State.RemoveGame(game);
        if (result == Wpf.Ui.Controls.MessageBoxResult.Secondary && managed)
        {
            TryDeleteFolder(game.Model.GameFolder);
        }

        MainWindow.Instance?.ShowLibrary();
        MainWindow.Instance?.LibraryPage.Select(null);
        MainWindow.Instance?.ShowToast($"{game.Title} was removed from your library.");
    }

    private static bool IsInside(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }

        var p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase) && p.Length > f.Length;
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
}
