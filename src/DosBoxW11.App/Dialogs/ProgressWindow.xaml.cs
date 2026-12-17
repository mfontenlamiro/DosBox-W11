using System.Windows;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Dialogs;

/// <summary>A small modal progress window for long-running work (downloads, extraction, copying).</summary>
public partial class ProgressWindow : FluentWindow
{
    private readonly CancellationTokenSource _cts = new();
    private bool _done;

    private ProgressWindow(string heading)
    {
        InitializeComponent();
        Heading.Text = heading;
        Closing += (_, e) =>
        {
            if (!_done)
            {
                e.Cancel = true;
                _cts.Cancel();
            }
        };
    }

    /// <summary>Runs <paramref name="work"/> while showing progress; the owner window is disabled meanwhile.</summary>
    public static async Task<T> RunAsync<T>(Window owner, string heading, Func<IProgress<(double Fraction, string Status)>, CancellationToken, Task<T>> work)
    {
        var window = new ProgressWindow(heading) { Owner = owner };
        var progress = new Progress<(double Fraction, string Status)>(p =>
        {
            window.Bar2.IsIndeterminate = p.Fraction <= 0;
            window.Bar2.Value = Math.Clamp(p.Fraction, 0, 1);
            window.Status.Text = p.Status;
        });

        owner.IsEnabled = false;
        window.Show();
        try
        {
            return await work(progress, window._cts.Token);
        }
        finally
        {
            window._done = true;
            window.Close();
            owner.IsEnabled = true;
            owner.Activate();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts.Cancel();
}
