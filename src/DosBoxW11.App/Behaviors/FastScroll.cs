using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DosBoxW11.App.Behaviors;

/// <summary>
/// Faster, smooth mouse-wheel scrolling for long grids of covers. Set <c>FastScroll.Speed</c> on a
/// ScrollViewer: one wheel notch moves <c>Speed × 120</c> pixels (WPF moves 48), gliding to the target.
/// </summary>
public static class FastScroll
{
    public static readonly DependencyProperty SpeedProperty = DependencyProperty.RegisterAttached(
        "Speed", typeof(double), typeof(FastScroll), new PropertyMetadata(0.0, OnSpeedChanged));

    private static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(double), typeof(FastScroll), new PropertyMetadata(double.NaN));

    private static readonly List<ScrollViewer> Moving = new();

    public static double GetSpeed(DependencyObject o) => (double)o.GetValue(SpeedProperty);

    public static void SetSpeed(DependencyObject o, double value) => o.SetValue(SpeedProperty, value);

    private static void OnSpeedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer viewer)
        {
            return;
        }

        viewer.PreviewMouseWheel -= OnWheel;
        if ((double)e.NewValue > 0)
        {
            viewer.PreviewMouseWheel += OnWheel;
        }
    }

    private static void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var viewer = (ScrollViewer)sender;
        if (viewer.ScrollableHeight <= 0 || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        e.Handled = true;
        var current = (double)viewer.GetValue(TargetProperty);
        var from = double.IsNaN(current) ? viewer.VerticalOffset : current;
        var target = Math.Clamp(from - (e.Delta * GetSpeed(viewer)), 0, viewer.ScrollableHeight);
        viewer.SetValue(TargetProperty, target);
        if (!Moving.Contains(viewer))
        {
            if (Moving.Count == 0)
            {
                CompositionTarget.Rendering += OnFrame;
            }

            Moving.Add(viewer);
        }
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        foreach (var viewer in Moving.ToList())
        {
            var target = Math.Clamp((double)viewer.GetValue(TargetProperty), 0, viewer.ScrollableHeight);
            var offset = viewer.VerticalOffset;
            var step = (target - offset) * 0.3;
            if (Math.Abs(target - offset) < 1 || !viewer.IsLoaded)
            {
                viewer.ScrollToVerticalOffset(target);
                viewer.SetValue(TargetProperty, double.NaN);
                Moving.Remove(viewer);
                continue;
            }

            viewer.ScrollToVerticalOffset(offset + step);
        }

        if (Moving.Count == 0)
        {
            CompositionTarget.Rendering -= OnFrame;
        }
    }
}
