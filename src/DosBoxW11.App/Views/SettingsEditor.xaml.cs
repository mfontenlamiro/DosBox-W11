using System.Windows;
using System.Windows.Controls;
using DosBoxW11.Core.Models;

namespace DosBoxW11.App.Views;

/// <summary>Editor for a <see cref="GameSettings"/> object (global defaults or one game).</summary>
public partial class SettingsEditor : UserControl
{
    public SettingsEditor()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => UpdateFixedCyclesRow();
    }

    private void OnCpuSpeedChanged(object sender, SelectionChangedEventArgs e) => UpdateFixedCyclesRow();

    private void UpdateFixedCyclesRow()
    {
        if (FixedCyclesRow is null)
        {
            return;
        }

        var mode = DataContext is GameSettings s ? s.CpuSpeed : CpuSpeedMode.Auto;
        if (CpuSpeedBox.SelectedValue is CpuSpeedMode selected)
        {
            mode = selected;
        }

        FixedCyclesRow.Visibility = mode == CpuSpeedMode.Fixed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PresetBox.SelectedItem is Option preset && int.TryParse(preset.Value, out var cycles) && DataContext is GameSettings s)
        {
            s.FixedCycles = cycles;
            CyclesBox.Text = cycles.ToString();
        }
    }
}
