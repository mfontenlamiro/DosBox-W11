using DosBoxW11.Core.Detection;

namespace DosBoxW11.App.ViewModels;

/// <summary>A program choice shown in combo boxes and lists. A null path means "none".</summary>
public sealed record ExeItem(string? Path, string Label, string Detail)
{
    public static ExeItem None { get; } = new(null, "(none)", "No setup program");

    public static ExeItem From(ExecutableCandidate c)
    {
        var role = c.Role switch
        {
            ExecutableRole.Game => "Game",
            ExecutableRole.Installer => "Installer",
            ExecutableRole.Setup => "Setup / sound configuration",
            _ => "Utility",
        };
        var size = c.Size > 0 ? $" · {c.Size / 1024.0:0} KB" : string.Empty;
        return new ExeItem(c.RelativePath, c.FileName.ToUpperInvariant(), $"{c.RelativePath}  ·  {role}{size}");
    }

    public override string ToString() => Label;
}
