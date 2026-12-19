using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DosBoxW11.App.Behaviors;

/// <summary>
/// Fast mouse-wheel scrolling with a little inertia for long grids of covers. Set <c>FastScroll.Speed</c>
/// on a ScrollViewer: one wheel notch travels about <c>Speed × 120</c> pixels (WPF moves 48). The list
/// glides and slows down gently instead of stopping dead, and the motion follows the real time between
/// frames, so it looks the same at any frame rate.
/// </summary>
public static class FastScroll
{
    public static readonly DependencyProperty SpeedProperty = DependencyProperty.RegisterAttached(
        "Speed", typeof(double), typeof(FastScroll), new PropertyMetadata(0.0, OnSpeedChanged));

    // How quickly the glide slows down (per second). Lower = more inertia.
    private const double Friction = 7.5;

    // Faster than this the list becomes a blur.
    private const double MaxVelocity = 14000;

    private static readonly Dictionary<ScrollViewer, Motion> Moving = new();
    private static TimeSpan _lastFrame;

    public static double GetSpeed(DependencyObject o) => (double)o.GetValue(SpeedProperty);

    public static void SetSpeed(DependencyObject o, double value) => o.SetValue(SpeedProperty, value);

    private sealed class Motion
    {
        public double Position;
        public double Velocity;
    }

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
        if (!Moving.TryGetValue(viewer, out var motion))
        {
            motion = new Motion { Position = viewer.VerticalOffset };
            if (Moving.Count == 0)
            {
                _lastFrame = TimeSpan.Zero;
                CompositionTarget.Rendering += OnFrame;
            }

            Moving[viewer] = motion;
        }

        // A glide that slows down by Friction per second travels Velocity / Friction pixels in all.
        var push = -e.Delta * GetSpeed(viewer) * Friction;
        if (Math.Sign(push) != Math.Sign(motion.Velocity))
        {
            motion.Velocity = 0; // turning the wheel the other way stops at once
        }

        motion.Velocity = Math.Clamp(motion.Velocity + push, -MaxVelocity, MaxVelocity);
    }

    private static void OnFrame(object? sender, EventArgs e)
    {
        // Rendering can fire more than once per frame: move only once per new frame.
        var now = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.Zero;
        if (now == _lastFrame)
        {
            return;
        }

        var dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Clamp((now - _lastFrame).TotalSeconds, 0.001, 0.05);
        _lastFrame = now;

        foreach (var (viewer, motion) in Moving.ToList())
        {
            var max = viewer.ScrollableHeight;
            var decay = Math.Exp(-Friction * dt);

            // Exact distance for this frame of an exponentially slowing glide.
            motion.Position += motion.Velocity * (1 - decay) / Friction;
            motion.Velocity *= decay;

            if (motion.Position <= 0 || motion.Position >= max)
            {
                motion.Position = Math.Clamp(motion.Position, 0, max);
                motion.Velocity = 0;
            }

            viewer.ScrollToVerticalOffset(motion.Position);
            if (Math.Abs(motion.Velocity) < 8 || !viewer.IsLoaded)
            {
                Moving.Remove(viewer);
            }
        }

        if (Moving.Count == 0)
        {
            CompositionTarget.Rendering -= OnFrame;
        }
    }
}
