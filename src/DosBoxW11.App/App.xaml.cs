using System.IO;
using System.Windows;
using System.Windows.Threading;
using DosBoxW11.App.Services;
using DosBoxW11.Core.Engine;
using DosBoxW11.Core.Models;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace DosBoxW11.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        AppState state;
        try
        {
            state = AppState.Initialize();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show("DOSBox W11 could not start:\n\n" + ex.Message, "DOSBox W11", System.Windows.MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        ApplyTheme(state.Settings.Theme);

        // "--play <id>" starts a game straight from a desktop shortcut without showing the library.
        var playIndex = Array.FindIndex(e.Args, a => a.Equals("--play", StringComparison.OrdinalIgnoreCase));
        if (playIndex >= 0 && playIndex + 1 < e.Args.Length && state.Find(e.Args[playIndex + 1]) is { } game && game.IsInstalled)
        {
            try
            {
                await state.Launcher.RunAsync(game, LaunchMode.Play);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message, "DOSBox W11", System.Windows.MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            Shutdown(0);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Closed += (_, _) => Shutdown(0);
        window.Show();
    }

    public static void ApplyTheme(AppTheme theme)
    {
        switch (theme)
        {
            case AppTheme.Light:
                ApplicationThemeManager.Apply(ApplicationTheme.Light, WindowBackdropType.Mica, true);
                break;
            case AppTheme.System:
                ApplicationThemeManager.ApplySystemTheme(true);
                break;
            default:
                ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica, true);
                break;
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var log = Path.Combine(AppState.Current?.Paths.LogsDir ?? Path.GetTempPath(), "errors.log");
            File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }

        System.Windows.MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "DOSBox W11", System.Windows.MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
