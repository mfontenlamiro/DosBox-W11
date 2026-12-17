using System.IO;

namespace DosBoxW11.App.Services;

/// <summary>Creates Windows shortcuts (.lnk) that start a game directly.</summary>
public static class ShortcutService
{
    public static string CreateDesktopShortcut(string title, string gameId, string? iconPath)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var safe = Core.Util.DosPath.SafeFolderName(title);
        var lnk = Path.Combine(desktop, safe + ".lnk");
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine the launcher path.");

        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is not available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic shortcut = shell.CreateShortcut(lnk);
            shortcut.TargetPath = exe;
            shortcut.Arguments = $"--play {gameId}";
            shortcut.WorkingDirectory = Path.GetDirectoryName(exe);
            shortcut.Description = $"Play {title}";
            shortcut.IconLocation = iconPath is not null && File.Exists(iconPath) && iconPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                ? iconPath + ",0"
                : exe + ",0";
            shortcut.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }

        return lnk;
    }
}
