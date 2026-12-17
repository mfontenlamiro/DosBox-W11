namespace DosBoxW11.Core.Models;

/// <summary>CPU speed strategy.</summary>
public enum CpuSpeedMode
{
    /// <summary>Let the engine decide (fixed speed for real-mode games, maximum for protected-mode games).</summary>
    Auto,

    /// <summary>As fast as the host can emulate.</summary>
    Max,

    /// <summary>A fixed number of emulated cycles per millisecond (for speed-sensitive games).</summary>
    Fixed,

    /// <summary>
    /// Fixed speed matching the PC of the game's release year (see <see cref="Engine.PcEras"/>).
    /// Falls back to <see cref="Auto"/> when the year is unknown.
    /// </summary>
    Era,
}

/// <summary>
/// Emulation and presentation settings for a game. Values that map to DOSBox settings use the
/// DOSBox Staging option names; <see cref="Engine.DosBoxConfigBuilder"/> translates them for other engines.
/// </summary>
public sealed class GameSettings
{
    // ---- Display -------------------------------------------------------------------------

    public bool Fullscreen { get; set; } = true;

    /// <summary>Shader (DOSBox Staging <c>[render] shader</c>), e.g. crt-auto, sharp, bilinear.</summary>
    public string Shader { get; set; } = "crt-auto";

    /// <summary><c>[render] aspect</c>: auto, on, square-pixels, off, stretch.</summary>
    public string AspectCorrection { get; set; } = "auto";

    /// <summary><c>[render] integer_scaling</c>: auto, vertical, horizontal, off.</summary>
    public string IntegerScaling { get; set; } = "auto";

    /// <summary><c>[render] viewport</c>: fit, or a size like 1280x960 / 90%.</summary>
    public string Viewport { get; set; } = "fit";

    /// <summary><c>[render] crt_color_profile</c>: auto, none, ebu, p22, smpte-c, philips, trinitron.</summary>
    public string CrtColorProfile { get; set; } = "auto";

    /// <summary><c>[render] dedithering</c>: off, on, or a strength.</summary>
    public string Dedithering { get; set; } = "off";

    /// <summary><c>[render] deinterlacing</c>: off, on, light, medium, strong, full.</summary>
    public string Deinterlacing { get; set; } = "off";

    /// <summary>When true the image adjustment values below are written to the configuration.</summary>
    public bool CustomImageAdjustments { get; set; }

    public int Brightness { get; set; } = 45;

    public int Contrast { get; set; } = 65;

    public int Gamma { get; set; }

    public int Saturation { get; set; }

    public bool VSync { get; set; }

    // ---- Machine / CPU -------------------------------------------------------------------

    /// <summary><c>[dosbox] machine</c>: svga_s3, svga_et4000, vesa_nolfb, ega, cga, tandy, pcjr, hercules ...</summary>
    public string Machine { get; set; } = "svga_s3";

    /// <summary>Memory in MB.</summary>
    public int MemoryMb { get; set; } = 16;

    public CpuSpeedMode CpuSpeed { get; set; } = CpuSpeedMode.Era;

    /// <summary>Cycles used when <see cref="CpuSpeed"/> is <see cref="CpuSpeedMode.Fixed"/>.</summary>
    public int FixedCycles { get; set; } = 20000;

    /// <summary><c>[cpu] core</c>: auto, normal, simple, dynamic.</summary>
    public string CpuCore { get; set; } = "auto";

    /// <summary><c>[cpu] cputype</c>: auto, 386, 386_fast, 486, pentium, pentium_mmx ...</summary>
    public string CpuType { get; set; } = "auto";

    // ---- Audio ---------------------------------------------------------------------------

    /// <summary><c>[sblaster] sbtype</c>: sb16, sbpro2, sbpro1, sb2, sb1, gb, ess, none.</summary>
    public string SoundBlaster { get; set; } = "sb16";

    /// <summary>Gravis UltraSound.</summary>
    public bool GravisUltrasound { get; set; }

    /// <summary><c>[midi] mididevice</c>: port (host MIDI), fluidsynth, mt32, soundcanvas, none.</summary>
    public string MidiDevice { get; set; } = "port";

    public bool PcSpeaker { get; set; } = true;

    // ---- Input ---------------------------------------------------------------------------

    /// <summary><c>[mouse] mouse_capture</c>: onclick, onstart, seamless, nomouse.</summary>
    public string MouseCapture { get; set; } = "onstart";

    public int MouseSensitivity { get; set; } = 100;

    // ---- Extras --------------------------------------------------------------------------

    /// <summary>3dfx Voodoo (Glide) emulation.</summary>
    public bool Voodoo { get; set; } = true;

    /// <summary>DOS commands run before the game starts (e.g. <c>loadfix</c>, a TSR, SET BLASTER=...).</summary>
    public string? PreLaunchCommands { get; set; }

    /// <summary>Raw configuration text appended last (INI format), for anything the UI does not cover.</summary>
    public string? ExtraConfig { get; set; }

    public GameSettings Clone()
    {
        var copy = (GameSettings)MemberwiseClone();
        return copy;
    }
}
