namespace DosBoxW11.App.Services;

/// <summary>
/// Background work shown in the main window's activity indicator (a spinning ring with a status text and,
/// when the work can be stopped, a cancel button). Dispose it when the work ends.
/// </summary>
public sealed class Activity : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;

    private Activity(string text, bool canCancel)
    {
        Text = text;
        CanCancel = canCancel;
    }

    /// <summary>Fires on the UI thread whenever the list of activities or a status text changes.</summary>
    public static event Action? Changed;

    private static readonly List<Activity> Running = new();

    /// <summary>The activity shown in the indicator (the most recent one), or null when idle.</summary>
    public static Activity? Current
    {
        get
        {
            lock (Running)
            {
                return Running.Count > 0 ? Running[^1] : null;
            }
        }
    }

    public static int Count
    {
        get
        {
            lock (Running)
            {
                return Running.Count;
            }
        }
    }

    public string Text { get; private set; }

    public bool CanCancel { get; }

    public CancellationToken Token => _cts.Token;

    public static Activity Begin(string text, bool canCancel = false)
    {
        var activity = new Activity(text, canCancel);
        lock (Running)
        {
            Running.Add(activity);
        }

        Notify();
        return activity;
    }

    public void Report(string text)
    {
        Text = text;
        Notify();
    }

    public void Cancel()
    {
        _cts.Cancel();
        Report("Stopping…");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (Running)
        {
            Running.Remove(this);
        }

        Notify();
        _cts.Dispose();
    }

    private static void Notify()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            Changed?.Invoke();
        }
        else
        {
            dispatcher.BeginInvoke(() => Changed?.Invoke());
        }
    }
}
