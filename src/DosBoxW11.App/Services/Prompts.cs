using System.IO;
using System.Windows;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Services;

/// <summary>Standard dialogs in the Windows 11 style.</summary>
public static class Prompts
{
    public const string ImageFilter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*";

    public const string GameFileFilter =
        "Games (ZIP, 7z, CD and floppy images)|*.zip;*.7z;*.iso;*.cue;*.bin;*.img;*.ima;*.vfd;*.ins;*.gog;*.chd;*.mdf;*.exe;*.com;*.bat|" +
        "Archives (ZIP, 7z)|*.zip;*.7z|CD images|*.iso;*.cue;*.bin;*.img;*.ins;*.chd;*.mdf|Floppy images|*.img;*.ima;*.vfd;*.flp|DOS programs|*.exe;*.com;*.bat|All files|*.*";

    public static async Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool danger = false)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = message,
            PrimaryButtonText = confirmText,
            CloseButtonText = "Cancel",
            PrimaryButtonAppearance = danger ? ControlAppearance.Danger : ControlAppearance.Primary,
        };
        var result = await box.ShowDialogAsync();
        return result == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }

    public static async Task InfoAsync(string title, string message)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = title,
            Content = message,
            CloseButtonText = "OK",
        };
        await box.ShowDialogAsync();
    }

    public static string? PickFolder(Window? owner, string title, string? initial = null)
    {
        var dialog = new OpenFolderDialog { Title = title };
        if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
        {
            dialog.InitialDirectory = initial;
        }

        return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    }

    public static string[] PickFiles(Window? owner, string title, string filter, bool multiple, string? initial = null)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, Multiselect = multiple };
        if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
        {
            dialog.InitialDirectory = initial;
        }

        return dialog.ShowDialog(owner) == true ? dialog.FileNames : Array.Empty<string>();
    }

    public static string? PickFile(Window? owner, string title, string filter, string? initial = null) =>
        PickFiles(owner, title, filter, false, initial).FirstOrDefault();
}
