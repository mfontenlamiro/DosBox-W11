using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Models;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Views;

/// <summary>The game page: hero banner, PLAY / INSTALL, statistics, screenshots and notes.</summary>
public partial class GameDetailsView : UserControl
{
    private GameViewModel? _game;

    public GameDetailsView()
    {
        InitializeComponent();
    }

    public event RoutedEventHandler? BackRequested;

    public GameViewModel? Game
    {
        get => _game;
        set
        {
            if (_game is not null)
            {
                _game.PropertyChanged -= OnGamePropertyChanged;
            }

            _game = value;
            DataContext = value;
            if (_game is not null)
            {
                _game.PropertyChanged += OnGamePropertyChanged;
            }

            Reload();
        }
    }

    private Window Owner => Window.GetWindow(this)!;

    /// <summary>Updates the parts of the page that are not data-bound.</summary>
    public void Reload()
    {
        if (_game is null)
        {
            return;
        }

        var m = _game.Model;
        DeveloperText.Text = string.IsNullOrWhiteSpace(m.Developer) ? "—" : m.Developer;
        PublisherText.Text = string.IsNullOrWhiteSpace(m.Publisher) ? "—" : m.Publisher;
        YearText.Text = m.Year?.ToString() ?? "—";
        GenreText.Text = string.IsNullOrWhiteSpace(m.Genre) ? "—" : m.Genre;
        NotesBox.Text = m.Notes ?? string.Empty;
        AboutCard.Visibility = string.IsNullOrWhiteSpace(m.Description) ? Visibility.Collapsed : Visibility.Visible;
        AboutText.Text = m.Description ?? string.Empty;
        AboutLink.IsEnabled = !string.IsNullOrWhiteSpace(m.InfoUrl);
        EmulatedPcText.Text = EmulatedPc(m);
        UpdateForceEngineCard();

        // Low-resolution game screenshots look best with sharp pixels; photos and box art with smoothing.
        var heroWidth = Converters.PathToImageConverter.PixelWidth(_game.HeroPath);
        RenderOptions.SetBitmapScalingMode(HeroBorder, heroWidth is > 0 and <= 800 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        UpdateButtons();
    }

    /// <summary>Shows the Force Engine card for STAR WARS: Dark Forces (any game folder holding DARK.GOB).</summary>
    private void UpdateForceEngineCard()
    {
        var data = _game is null ? null : ForceEngine.FindDataFolder(_game.Model);
        ForceEngineCard.Visibility = data is null ? Visibility.Collapsed : Visibility.Visible;
        if (data is null || _game is null)
        {
            return;
        }

        var exe = AppState.Current.Engines.ResolveForceEngine(AppState.Current.Settings);
        var missing = ForceEngine.MissingFiles(data);
        var hd = ForceEngine.HasHdPack(data);
        ForceEngineSwitch.IsChecked = _game.Model.UseForceEngine;

        var lines = new List<string>
        {
            exe is null
                ? "The Force Engine is not installed yet. It is downloaded the first time you play with it (free, open source)."
                : $"{EngineManager.ForceEngineDisplayName(exe)} is installed.",
            hd
                ? ForceEngine.HasHdMod(data) ? "HD pack installed: HD textures and sprites, with per-level colour fixes." : "HD pack installed (HD textures and sprites)."
                : "No HD pack: the original textures are shown, rendered in 4K.",
        };
        if (missing.Count > 0)
        {
            lines.Add("Missing game files: " + string.Join(", ", missing) + ". The Force Engine needs the full game.");
        }

        ForceEngineText.Text = string.Join("\n", lines);
        ForceEngineDownloadButton.Content = exe is null ? "Download The Force Engine" : "Update The Force Engine";
        ForceEngineDownloadButton.Visibility = exe is null || AppState.Current.Engines.IsOwnForceEngine(exe) ? Visibility.Visible : Visibility.Collapsed;
        HdPackInstallButton.Content = hd ? "Replace HD pack…" : "Install HD pack…";
        HdPackRemoveButton.Visibility = hd ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnForceEngineToggle(object sender, RoutedEventArgs e)
    {
        if (_game is not null)
        {
            GameActions.SetUseForceEngine(_game, ForceEngineSwitch.IsChecked == true);
            UpdateForceEngineCard();
        }
    }

    private async void OnDownloadForceEngine(object sender, RoutedEventArgs e)
    {
        await GameActions.DownloadForceEngineAsync(Owner);
        UpdateForceEngineCard();
    }

    private async void OnInstallHdPack(object sender, RoutedEventArgs e)
    {
        if (_game is not null)
        {
            await GameActions.InstallHdPackAsync(Owner, _game);
            UpdateForceEngineCard();
        }
    }

    private async void OnRemoveHdPack(object sender, RoutedEventArgs e)
    {
        if (_game is not null)
        {
            await GameActions.RemoveHdPackAsync(_game);
            UpdateForceEngineCard();
        }
    }

    /// <summary>Describes the PC the game runs on, e.g. "486DX/2 66 MHz (1994 game)".</summary>
    private static string EmulatedPc(Game m)
    {
        var s = m.EffectiveSettings(AppState.Current.Settings);
        switch (s.CpuSpeed)
        {
            case CpuSpeedMode.Era when PcEras.ForYear(m.Year) is { } era:
                return $"{era.Cpu} — matches a {m.Year} game";
            case CpuSpeedMode.Era:
                return "DOSBox default speed (release year unknown)";
            case CpuSpeedMode.Fixed:
                var preset = PcEras.All.FirstOrDefault(e => e.Cycles == s.FixedCycles);
                return preset is null ? $"{s.FixedCycles:N0} cycles" : $"{preset.Cpu} ({s.FixedCycles:N0} cycles)";
            case CpuSpeedMode.Max:
                return "As fast as possible";
            default:
                return "DOSBox default speed";
        }
    }

    private void OnOpenInfoUrl(object sender, RoutedEventArgs e)
    {
        if (_game?.Model.InfoUrl is { } url)
        {
            GameActions.OpenUrl(url);
        }
    }

    private void OnGamePropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        Dispatcher.Invoke(() =>
        {
            if (string.IsNullOrEmpty(e.PropertyName))
            {
                Reload();
            }
            else
            {
                UpdateButtons();
            }
        });

    private void UpdateButtons()
    {
        if (_game is null)
        {
            return;
        }

        var installed = _game.IsInstalled;
        PrimaryButton.Background = (System.Windows.Media.Brush)FindResource(installed ? "PlayBrush" : "InstallBrush");
        PrimaryButton.Tag = FindResource(installed ? "PlayHoverBrush" : "InstallHoverBrush");
        PrimaryIcon.Symbol = _game.IsRunning ? SymbolRegular.Window24 : installed ? SymbolRegular.Play24 : SymbolRegular.ArrowDownload24;
        FavoriteIcon.Filled = _game.Favorite;
        FavoriteIcon.Foreground = _game.Favorite ? System.Windows.Media.Brushes.Gold : (System.Windows.Media.Brush)FindResource("TextFillColorPrimaryBrush");
    }

    private void OnBack(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, e);

    private async void OnPrimary(object sender, RoutedEventArgs e)
    {
        if (_game is null)
        {
            return;
        }

        if (_game.IsRunning)
        {
            AppState.Current.Launcher.Focus();
            return;
        }

        await GameActions.PlayAsync(Owner, _game);
    }

    private async void OnAutoInstall(object sender, RoutedEventArgs e)
    {
        if (_game is not null)
        {
            await AutoInstaller.InstallAsync(new[] { _game });
        }
    }

    private async void OnSetup(object sender, RoutedEventArgs e)
    {
        if (_game is not null)
        {
            await GameActions.SetupAsync(Owner, _game);
        }
    }

    private void OnFavorite(object sender, RoutedEventArgs e)
    {
        if (_game is null)
        {
            return;
        }

        _game.Favorite = !_game.Favorite;
        AppState.Current.SaveLibrary();
        UpdateButtons();
    }

    private void OnSettings(object sender, RoutedEventArgs e)
    {
        if (_game is not null)
        {
            GameActions.EditSettings(Owner, _game);
            Reload();
        }
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        if (_game is null)
        {
            return;
        }

        var game = _game;
        var owner = Owner;
        var menu = new ContextMenu();
        if (game.IsInstalled)
        {
            menu.Items.Add(LibraryPage.Item("Choose game program…", SymbolRegular.Apps24, () => GameActions.ChooseExecutable(owner, game)));
            if (!string.IsNullOrWhiteSpace(game.Model.SetupExecutable))
            {
                menu.Items.Add(LibraryPage.Item("Run sound setup", SymbolRegular.Speaker224, async () => await GameActions.SetupAsync(owner, game)));
            }
        }
        else
        {
            menu.Items.Add(LibraryPage.Item("Mark as installed and choose program…", SymbolRegular.CheckmarkCircle24, async () => await GameActions.CompleteInstallAsync(owner, game)));
        }

        menu.Items.Add(LibraryPage.Item("Open DOS prompt (advanced)", SymbolRegular.WindowConsole20, async () => await GameActions.DosPromptAsync(owner, game)));
        menu.Items.Add(new Separator());
        menu.Items.Add(LibraryPage.Item("Identify game and download info…", SymbolRegular.Search24, async () => await GameActions.IdentifyAsync(owner, game)));
        menu.Items.Add(LibraryPage.Item("Change cover art…", SymbolRegular.Image24, () => GameActions.SetImage(owner, game, hero: false)));
        menu.Items.Add(LibraryPage.Item("Change banner image…", SymbolRegular.ImageMultiple24, () => GameActions.SetImage(owner, game, hero: true)));
        menu.Items.Add(LibraryPage.Item("Create desktop shortcut", SymbolRegular.Desktop24, () => GameActions.CreateShortcut(game)));
        menu.Items.Add(LibraryPage.Item("Open game folder", SymbolRegular.FolderOpen24, () => GameActions.OpenFolder(game.Model.GameFolder)));
        menu.Items.Add(new Separator());
        menu.Items.Add(LibraryPage.Item("Remove from library…", SymbolRegular.Delete24, async () => await GameActions.RemoveAsync(owner, game)));
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnOpenScreenshots(object sender, RoutedEventArgs e)
    {
        if (_game is not null)
        {
            GameActions.OpenFolder(_game.CapturesDir);
        }
    }

    private void OnScreenshot(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string file })
        {
            GameActions.OpenFile(file);
        }
    }

    private void OnNotesLostFocus(object sender, RoutedEventArgs e)
    {
        if (_game is null)
        {
            return;
        }

        var text = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text;
        if (text != _game.Model.Notes)
        {
            _game.Model.Notes = text;
            AppState.Current.SaveLibrary();
        }
    }
}
