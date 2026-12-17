using System.Diagnostics;
using System.Text;

namespace DosBoxW11.App.Services;

/// <summary>
/// Keeps a running game on the chosen monitor. DOSBox is already told which display to use, but on
/// multi-monitor setups windows can still appear elsewhere (DPI changes, monitor re-ordering, the user
/// dragging the window, engines without a display option). The guard polls the game's windows and moves
/// any window that is not on the target monitor back to it. Optionally it also confines the mouse cursor
/// to the game monitor while the game has focus, so it never slips onto the side screens.
/// </summary>
public sealed class GameWindowGuard : IDisposable
{
    private readonly Process _process;
    private readonly MonitorInfo _target;
    private readonly bool _keepOnMonitor;
    private readonly bool _confineCursor;
    private readonly Timer _timer;
    private bool _clipped;
    private bool _disposed;
    private int _ticks;
    private int _busy;

    public GameWindowGuard(Process process, MonitorInfo target, bool keepOnMonitor, bool confineCursor)
    {
        _process = process;
        _target = target;
        _keepOnMonitor = keepOnMonitor;
        _confineCursor = confineCursor;
        _timer = new Timer(_ => Tick(), null, 200, 300);
    }

    private void Tick()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return;
        }

        try
        {
            if (_process.HasExited)
            {
                Dispose();
                return;
            }

            _ticks++;
            var windows = FindProcessWindows((uint)_process.Id);
            if (_keepOnMonitor)
            {
                foreach (var hwnd in windows)
                {
                    EnsureOnTarget(hwnd);
                }
            }

            if (_confineCursor)
            {
                var foreground = Native.GetForegroundWindow();
                var gameHasFocus = foreground != IntPtr.Zero && windows.Contains(foreground);
                if (gameHasFocus)
                {
                    // Only widen-proof the clip: if the engine already confines the cursor to its own window
                    // (mouse captured), that tighter clip is inside the monitor and is left alone. Windows
                    // resets clipping on focus changes, so this is re-checked every tick.
                    var bounds = _target.Bounds;
                    if (!Native.GetClipCursor(out var current) || !IsInside(current, bounds))
                    {
                        Native.ClipCursor(ref bounds);
                    }

                    _clipped = true;
                }
                else if (_clipped)
                {
                    Native.ClipCursorNull(IntPtr.Zero);
                    _clipped = false;
                }
            }
        }
        catch (InvalidOperationException)
        {
            Dispose();
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void EnsureOnTarget(IntPtr hwnd)
    {
        if (Native.IsIconic(hwnd) || !Native.GetWindowRect(hwnd, out var rect) || rect.Width <= 1 || rect.Height <= 1)
        {
            return;
        }

        var monitor = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
        if (monitor == _target.Handle)
        {
            return;
        }

        var current = MonitorService.GetMonitors().FirstOrDefault(m => m.Handle == monitor);
        var isFullscreen = current is not null && rect.Left <= current.Bounds.Left && rect.Top <= current.Bounds.Top
                           && rect.Right >= current.Bounds.Right && rect.Bottom >= current.Bounds.Bottom;

        if (isFullscreen)
        {
            var b = _target.Bounds;
            Native.SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }
        else
        {
            var wa = _target.WorkArea;
            var w = Math.Min(rect.Width, wa.Width);
            var h = Math.Min(rect.Height, wa.Height);
            var x = wa.Left + ((wa.Width - w) / 2);
            var y = wa.Top + ((wa.Height - h) / 2);
            Native.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        }

        // Bring the cursor along on the first correction so input lands on the game.
        if (_ticks < 20 && _confineCursor)
        {
            var c = _target.Bounds;
            Native.SetCursorPos(c.Left + (c.Width / 2), c.Top + (c.Height / 2));
        }
    }

    private static bool IsInside(Native.RECT inner, Native.RECT outer) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;

    /// <summary>Visible top-level windows of a process, ignoring console windows.</summary>
    public static HashSet<IntPtr> FindProcessWindows(uint pid)
    {
        var result = new HashSet<IntPtr>();
        var sb = new StringBuilder(256);
        Native.EnumWindows((hwnd, _) =>
        {
            Native.GetWindowThreadProcessId(hwnd, out var windowPid);
            if (windowPid != pid || !Native.IsWindowVisible(hwnd))
            {
                return true;
            }

            sb.Clear();
            Native.GetClassName(hwnd, sb, sb.Capacity);
            if (sb.ToString() != "ConsoleWindowClass")
            {
                result.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        return result;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Dispose();
        if (_clipped)
        {
            Native.ClipCursorNull(IntPtr.Zero);
            _clipped = false;
        }
    }
}
