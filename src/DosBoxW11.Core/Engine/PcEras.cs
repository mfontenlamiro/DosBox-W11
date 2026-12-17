namespace DosBoxW11.Core.Engine;

/// <summary>A reference PC: the high-end gaming machine of a period, and its DOSBox cycle equivalent.</summary>
/// <param name="FromYear">First release year this PC is used for.</param>
/// <param name="Cpu">CPU name shown to the user.</param>
/// <param name="Cycles">Approximate DOSBox Staging cycles per millisecond (from the Staging documentation).</param>
public sealed record PcEra(int FromYear, string Cpu, int Cycles)
{
    public string Label => $"{Cpu} ({Cycles:N0} cycles)";
}

/// <summary>
/// Maps a game's release year to the PC it was designed for, so speed-sensitive games run at
/// their intended speed instead of as fast as a modern computer can emulate.
/// </summary>
/// <remarks>
/// Each era is the high-end gaming PC most people buying games that year had, not the most
/// expensive workstation on sale. Cycle values follow the DOSBox Staging reference table
/// (8088 = 300, 286-8 = 700, 286-12 = 1500, 386SX-20 = 3000, 386DX-33 = 6000, 386DX-40 = 8000,
/// 486DX-33 = 12000, 486DX/2-66 = 25000, Pentium 90 = 50000, Pentium MMX-166 = 100000,
/// Pentium II 300 = 200000); Pentium 133 is interpolated.
/// </remarks>
public static class PcEras
{
    public static IReadOnlyList<PcEra> All { get; } = new[]
    {
        new PcEra(0, "8088 4.77 MHz (IBM PC)", 300),
        new PcEra(1984, "286 8 MHz (IBM AT)", 700),
        new PcEra(1987, "286 12 MHz", 1500),
        new PcEra(1989, "386SX 20 MHz", 3000),
        new PcEra(1990, "386DX 33 MHz", 6000),
        new PcEra(1991, "386DX 40 MHz", 8000),
        new PcEra(1992, "486DX 33 MHz", 12000),
        new PcEra(1993, "486DX/2 66 MHz", 25000),
        new PcEra(1995, "Pentium 90 MHz", 50000),
        new PcEra(1996, "Pentium 133 MHz", 70000),
        new PcEra(1997, "Pentium MMX 166 MHz", 100000),
        new PcEra(1998, "Pentium II 300 MHz", 200000),
    };

    /// <summary>The reference PC for a release year, or null when the year is unknown.</summary>
    public static PcEra? ForYear(int? year)
    {
        if (year is not int y || y < 1970 || y > 2100)
        {
            return null;
        }

        PcEra result = All[0];
        foreach (var era in All)
        {
            if (y >= era.FromYear)
            {
                result = era;
            }
        }

        return result;
    }
}
