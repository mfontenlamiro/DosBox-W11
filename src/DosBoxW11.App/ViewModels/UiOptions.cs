using DosBoxW11.Core.Models;

namespace DosBoxW11.App.ViewModels;

/// <summary>A selectable typed value with an English label.</summary>
public sealed record ValueOption(object Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Option lists for settings whose values are not strings.</summary>
public static class UiOptions
{
    public static IReadOnlyList<ValueOption> CpuSpeeds { get; } = new[]
    {
        new ValueOption(CpuSpeedMode.Era, "Match the game's era (recommended)"),
        new ValueOption(CpuSpeedMode.Fixed, "Choose a PC / fixed speed"),
        new ValueOption(CpuSpeedMode.Auto, "DOSBox default"),
        new ValueOption(CpuSpeedMode.Max, "Maximum speed"),
    };

    public static IReadOnlyList<ValueOption> MemorySizes { get; } = new[]
    {
        new ValueOption(4, "4 MB"),
        new ValueOption(8, "8 MB"),
        new ValueOption(16, "16 MB (recommended)"),
        new ValueOption(32, "32 MB"),
        new ValueOption(64, "64 MB"),
    };

    public static IReadOnlyList<ValueOption> Themes { get; } = new[]
    {
        new ValueOption(AppTheme.Dark, "Dark"),
        new ValueOption(AppTheme.Light, "Light"),
        new ValueOption(AppTheme.System, "Use Windows setting"),
    };

    public static IReadOnlyList<ValueOption> Engines { get; } = new[]
    {
        new ValueOption("auto", "Detect automatically"),
        new ValueOption(EngineKind.Staging, "DOSBox Staging"),
        new ValueOption(EngineKind.DosBoxX, "DOSBox-X"),
        new ValueOption(EngineKind.Classic, "DOSBox 0.74 (original)"),
    };

    public static IReadOnlyList<string> Filters { get; } = new[] { "All games", "Installed", "Need installing", "Favorites", "Recently played" };

    public static IReadOnlyList<string> Sorts { get; } = new[] { "Name", "Recently played", "Most played", "Recently added" };
}
