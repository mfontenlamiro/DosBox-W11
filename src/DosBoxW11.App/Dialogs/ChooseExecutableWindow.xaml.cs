using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using DosBoxW11.App.Services;
using DosBoxW11.App.ViewModels;
using DosBoxW11.Core.Detection;
using Wpf.Ui.Controls;

namespace DosBoxW11.App.Dialogs;

/// <summary>Lets the user confirm or pick the program that starts a game.</summary>
public partial class ChooseExecutableWindow : FluentWindow
{
    private readonly ObservableCollection<ExeItem> _items;
    private readonly ObservableCollection<ExeItem> _setups;
    private readonly string? _gameFolder;

    public ChooseExecutableWindow(string gameTitle, IReadOnlyList<ExecutableCandidate> candidates, string? selected,
        string? selectedSetup, string heading, string message, string? gameFolder = null)
    {
        InitializeComponent();
        Bar.Title = gameTitle;
        Heading.Text = heading;
        Message.Text = message;
        _gameFolder = gameFolder;

        _items = new ObservableCollection<ExeItem>(candidates.Select(ExeItem.From));
        ProgramList.ItemsSource = _items;
        ProgramList.SelectedItem = _items.FirstOrDefault(i => string.Equals(i.Path, selected, StringComparison.OrdinalIgnoreCase)) ?? _items.FirstOrDefault();
        if (ProgramList.SelectedItem is not null)
        {
            ProgramList.ScrollIntoView(ProgramList.SelectedItem);
        }

        _setups = new ObservableCollection<ExeItem>(new[] { ExeItem.None }.Concat(_items));
        SetupBox.ItemsSource = _setups;
        SetupBox.SelectedItem = _setups.FirstOrDefault(i => i.Path is not null && string.Equals(i.Path, selectedSetup, StringComparison.OrdinalIgnoreCase)) ?? ExeItem.None;
    }

    public string? SelectedExecutable { get; private set; }

    public string? SelectedSetup { get; private set; }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var file = Prompts.PickFile(this, "Choose the game program", "DOS programs|*.exe;*.com;*.bat|All files|*.*", _gameFolder);
        if (file is null)
        {
            return;
        }

        if (_gameFolder is null || !Path.GetFullPath(file).StartsWith(Path.GetFullPath(_gameFolder), StringComparison.OrdinalIgnoreCase))
        {
            _ = Prompts.InfoAsync("Program outside the game folder", "Please choose a program inside the game's folder. To use another folder, change the game folder in the game's settings first.");
            return;
        }

        var rel = Path.GetRelativePath(_gameFolder, file);
        var item = new ExeItem(rel, Path.GetFileName(file).ToUpperInvariant(), rel + "  ·  chosen manually");
        _items.Insert(0, item);
        _setups.Insert(1, item);
        ProgramList.SelectedItem = item;
    }

    private void OnDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ProgramList.SelectedItem is ExeItem)
        {
            OnOk(sender, e);
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (ProgramList.SelectedItem is not ExeItem item)
        {
            return;
        }

        SelectedExecutable = item.Path;
        SelectedSetup = (SetupBox.SelectedItem as ExeItem)?.Path;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
