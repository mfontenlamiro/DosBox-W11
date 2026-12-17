namespace DosBoxW11.Core.Models;

/// <summary>A selectable value with a friendly English label.</summary>
public sealed record Option(string Value, string Label, string? Description = null)
{
    public override string ToString() => Label;
}

/// <summary>Lists of values offered in the settings UI, with friendly labels.</summary>
public static class OptionCatalog
{
    public static readonly IReadOnlyList<Option> Shaders = new[]
    {
        new Option("crt-auto", "CRT (adaptive, recommended)", "Authentic CRT look that adapts to the emulated graphics card and your screen resolution."),
        new Option("crt-auto-machine", "CRT (fixed monitor per machine)", "Emulates the monitor that shipped with the emulated machine."),
        new Option("crt-auto-arcade", "CRT (arcade / home computer)", "Lower resolution arcade-style CRT with thick scanlines."),
        new Option("crt-auto-arcade-sharp", "CRT (arcade, sharp)", "A sharper variant of the arcade CRT shader."),
        new Option("crt/vga-1080p", "CRT VGA (1080p tuned)", "VGA monitor emulation tuned for 1080p screens."),
        new Option("crt/crt-hyllian", "CRT Hyllian", "Classic Hyllian CRT shader."),
        new Option("sharp", "Sharp pixels", "Crisp, square pixels without blur, with smooth non-integer scaling."),
        new Option("nearest", "Nearest neighbour", "Raw pixels, no filtering."),
        new Option("bilinear", "Smooth (bilinear)", "Soft, blurred upscaling."),
        new Option("interpolation/catmull-rom", "Smooth (Catmull-Rom)", "Sharper bicubic-style upscaling."),
        new Option("scaler/xbr-lv3", "xBR pixel-art upscaler", "Smooths edges of pixel art."),
        new Option("scaler/advmame3x", "AdvMAME 3x", "Classic edge-smoothing scaler."),
    };

    public static readonly IReadOnlyList<Option> AspectModes = new[]
    {
        new Option("auto", "Authentic 4:3 (recommended)"),
        new Option("square-pixels", "Square pixels (no correction)"),
        new Option("stretch", "Stretch to fill the screen"),
    };

    public static readonly IReadOnlyList<Option> IntegerScalingModes = new[]
    {
        new Option("auto", "Automatic"),
        new Option("vertical", "Vertical integer scaling"),
        new Option("horizontal", "Horizontal integer scaling"),
        new Option("off", "Off (fill the screen)"),
    };

    public static readonly IReadOnlyList<Option> Viewports = new[]
    {
        new Option("fit", "Fit to screen"),
        new Option("90%", "90% of screen"),
        new Option("80%", "80% of screen"),
        new Option("1280x960", "1280 x 960"),
        new Option("1600x1200", "1600 x 1200"),
    };

    public static readonly IReadOnlyList<Option> CrtColorProfiles = new[]
    {
        new Option("auto", "Automatic"),
        new Option("none", "None (raw colours)"),
        new Option("ebu", "EBU (professional monitor)"),
        new Option("p22", "P22 (typical CRT)"),
        new Option("smpte-c", "SMPTE-C (American TV)"),
        new Option("philips", "Philips (home computer monitor)"),
        new Option("trinitron", "Sony Trinitron"),
    };

    public static readonly IReadOnlyList<Option> DeditheringModes = new[]
    {
        new Option("off", "Off"),
        new Option("on", "On (full strength)"),
    };

    public static readonly IReadOnlyList<Option> DeinterlacingModes = new[]
    {
        new Option("off", "Off"),
        new Option("light", "Light"),
        new Option("medium", "Medium"),
        new Option("strong", "Strong"),
        new Option("full", "Full"),
    };

    public static readonly IReadOnlyList<Option> Machines = new[]
    {
        new Option("svga_s3", "SVGA (S3 Trio64) — most games"),
        new Option("svga_et4000", "SVGA (Tseng ET4000)"),
        new Option("svga_et3000", "SVGA (Tseng ET3000)"),
        new Option("svga_paradise", "VGA (Paradise PVGA1A)"),
        new Option("vesa_nolfb", "VESA without linear framebuffer"),
        new Option("ega", "EGA"),
        new Option("cga", "CGA"),
        new Option("cga_mono", "CGA (monochrome monitor)"),
        new Option("tandy", "Tandy 1000"),
        new Option("pcjr", "IBM PCjr"),
        new Option("hercules", "Hercules"),
    };

    public static readonly IReadOnlyList<Option> MemorySizes = new[]
    {
        new Option("4", "4 MB"),
        new Option("8", "8 MB"),
        new Option("16", "16 MB (recommended)"),
        new Option("32", "32 MB"),
        new Option("64", "64 MB"),
    };

    public static readonly IReadOnlyList<Option> CpuCores = new[]
    {
        new Option("auto", "Automatic"),
        new Option("dynamic", "Dynamic (fastest)"),
        new Option("normal", "Normal (most compatible)"),
        new Option("simple", "Simple (old real-mode games)"),
    };

    public static readonly IReadOnlyList<Option> CpuTypes = new[]
    {
        new Option("auto", "Automatic"),
        new Option("386", "386"),
        new Option("386_fast", "386 (fast)"),
        new Option("486", "486"),
        new Option("pentium", "Pentium"),
        new Option("pentium_mmx", "Pentium MMX"),
    };

    public static readonly IReadOnlyList<Option> CycleSpeeds = new[]
    {
        new Option("auto", "Automatic (recommended)"),
        new Option("max", "Maximum"),
        new Option("fixed", "Fixed speed"),
    };

    /// <summary>Reference cycle values for common CPUs, shown as presets for the fixed speed mode.</summary>
    public static readonly IReadOnlyList<Option> CyclePresets = new[]
    {
        new Option("300", "8088 4.77 MHz (IBM PC XT)"),
        new Option("1000", "286 8 MHz"),
        new Option("3000", "286 / 386SX 12–16 MHz"),
        new Option("8000", "386DX 33 MHz"),
        new Option("25000", "486DX2 66 MHz"),
        new Option("60000", "Pentium 90 MHz"),
        new Option("100000", "Pentium 166 MHz"),
        new Option("200000", "Pentium II 300 MHz"),
    };

    public static readonly IReadOnlyList<Option> SoundBlasterTypes = new[]
    {
        new Option("sb16", "Sound Blaster 16"),
        new Option("sbpro2", "Sound Blaster Pro 2"),
        new Option("sbpro1", "Sound Blaster Pro"),
        new Option("sb2", "Sound Blaster 2.0"),
        new Option("sb1", "Sound Blaster 1.0"),
        new Option("gb", "Game Blaster"),
        new Option("none", "None"),
    };

    public static readonly IReadOnlyList<Option> MidiDevices = new[]
    {
        new Option("auto", "Automatic"),
        new Option("fluidsynth", "General MIDI (FluidSynth SoundFont)"),
        new Option("mt32", "Roland MT-32 (needs ROMs)"),
        new Option("soundcanvas", "Roland Sound Canvas (needs ROMs)"),
        new Option("none", "None"),
    };

    public static readonly IReadOnlyList<Option> MouseCaptureModes = new[]
    {
        new Option("onstart", "Capture on start (recommended for multi-monitor)"),
        new Option("onclick", "Capture on click"),
        new Option("seamless", "Seamless (cursor moves freely)"),
        new Option("nomouse", "No mouse"),
    };

    public static Option? Find(IEnumerable<Option> options, string? value) =>
        options.FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase));
}
