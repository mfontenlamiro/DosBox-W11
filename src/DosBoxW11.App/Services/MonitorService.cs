namespace DosBoxW11.App.Services;

/// <summary>A physical display.</summary>
public sealed record MonitorInfo(int Index, IntPtr Handle, string DeviceName, bool IsPrimary, Native.RECT Bounds, Native.RECT WorkArea)
{
    public string Label =>
        $"Display {Index + 1}{(IsPrimary ? " (primary)" : string.Empty)} — {Bounds.Width} × {Bounds.Height}";

    public override string ToString() => Label;
}

/// <summary>Enumerates monitors in the same order SDL uses on Windows: primary first, then the rest.</summary>
public static class MonitorService
{
    public static IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var raw = new List<(IntPtr Handle, Native.MONITORINFOEX Info)>();
        try
        {
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr _, ref Native.RECT _, IntPtr _) =>
            {
                var info = new Native.MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.MONITORINFOEX>() };
                if (Native.GetMonitorInfo(h, ref info))
                {
                    raw.Add((h, info));
                }

                return true;
            }, IntPtr.Zero);
        }
        catch (Exception)
        {
            // Not on Windows or the call failed: no monitor information.
        }

        var ordered = raw.Where(m => (m.Info.dwFlags & Native.MONITORINFOF_PRIMARY) != 0)
            .Concat(raw.Where(m => (m.Info.dwFlags & Native.MONITORINFOF_PRIMARY) == 0))
            .ToList();

        return ordered
            .Select((m, i) => new MonitorInfo(i, m.Handle, m.Info.szDevice, (m.Info.dwFlags & Native.MONITORINFOF_PRIMARY) != 0, m.Info.rcMonitor, m.Info.rcWork))
            .ToList();
    }

    /// <summary>The monitor with the given SDL-style index, falling back to the primary monitor.</summary>
    public static MonitorInfo? GetTarget(int index)
    {
        var monitors = GetMonitors();
        if (monitors.Count == 0)
        {
            return null;
        }

        return index >= 0 && index < monitors.Count ? monitors[index] : monitors[0];
    }
}
