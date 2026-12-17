using DosBoxW11.Core.Models;
using DosBoxW11.Core.Util;

namespace DosBoxW11.Core.Engine;

/// <summary>Builds a complete DOSBox configuration file for a game and engine flavour.</summary>
public static class DosBoxConfigBuilder
{
    public sealed record Context(
        Game Game,
        GameSettings Settings,
        AppSettings App,
        EngineKind Engine,
        string? MapperFile,
        string? CaptureDir);

    public static IniDocument Build(Context ctx, IEnumerable<string> autoexec)
    {
        var ini = ctx.Engine switch
        {
            EngineKind.Staging => BuildStaging(ctx),
            EngineKind.DosBoxX => BuildDosBoxX(ctx),
            _ => BuildClassic(ctx),
        };

        ini.AddAutoexec(autoexec);

        // User-provided raw configuration always wins.
        ini.MergeRaw(ctx.Settings.ExtraConfig);
        return ini;
    }

    private static IniDocument BuildStaging(Context ctx)
    {
        var s = ctx.Settings;
        var ini = new IniDocument();

        // --- Window / monitor -------------------------------------------------------------
        ini.Set("sdl", "fullscreen", s.Fullscreen);
        // SDL on Windows enumerates the primary monitor first, so display 0 is always the
        // primary monitor regardless of how many screens are attached.
        ini.Set("sdl", "display", Math.Max(0, ctx.App.GameDisplayIndex));
        ini.Set("sdl", "fullscreen_mode", "standard");
        ini.Set("sdl", "output", "opengl");
        ini.Set("sdl", "vsync", s.VSync ? "on" : "off");
        if (ctx.MapperFile is not null)
        {
            ini.Set("sdl", "mapperfile", ctx.MapperFile);
        }

        // --- Image -------------------------------------------------------------------------
        ini.Set("render", "shader", s.Shader);
        ini.Set("render", "aspect", s.AspectCorrection);
        ini.Set("render", "integer_scaling", s.IntegerScaling);
        ini.Set("render", "viewport", s.Viewport);
        ini.Set("render", "crt_color_profile", s.CrtColorProfile);
        ini.Set("render", "dedithering", s.Dedithering);
        ini.Set("render", "deinterlacing", s.Deinterlacing);
        if (s.CustomImageAdjustments)
        {
            ini.Set("render", "image_adjustments", true);
            ini.Set("render", "brightness", Math.Clamp(s.Brightness, 0, 100));
            ini.Set("render", "contrast", Math.Clamp(s.Contrast, 0, 100));
            ini.Set("render", "gamma", Math.Clamp(s.Gamma, -50, 50));
            ini.Set("render", "saturation", Math.Clamp(s.Saturation, -50, 50));
        }

        // --- Machine -----------------------------------------------------------------------
        ini.Set("dosbox", "machine", s.Machine);
        ini.Set("dosbox", "memsize", Math.Clamp(s.MemoryMb, 1, 256));
        if (ctx.App.QuietStartup)
        {
            ini.Set("dosbox", "startup_verbosity", "quiet");
        }

        // --- CPU ---------------------------------------------------------------------------
        ini.Set("cpu", "core", s.CpuCore);
        ini.Set("cpu", "cputype", s.CpuType);
        if (s.CpuSpeed == CpuSpeedMode.Max)
        {
            ini.Set("cpu", "cpu_cycles", "max");
            ini.Set("cpu", "cpu_cycles_protected", "max");
        }
        else if (FixedCycles(ctx) is int cycles)
        {
            // One fixed speed for real- and protected-mode code, like the original PC.
            ini.Set("cpu", "cpu_cycles", cycles);
            ini.Set("cpu", "cpu_cycles_protected", "auto");
            if (s.CpuSpeed == CpuSpeedMode.Fixed)
            {
                ini.Set("cpu", "cpu_throttle", false);
            }
        }

        // --- Audio -------------------------------------------------------------------------
        ini.Set("sblaster", "sbtype", s.SoundBlaster);
        ini.Set("gus", "gus", s.GravisUltrasound);
        // 'auto' / 'default' are deprecated in DOSBox Staging 0.83; 'port' is the host MIDI interface.
        ini.Set("midi", "mididevice", s.MidiDevice is "auto" or "default" or "" ? "port" : s.MidiDevice);
        if (!string.IsNullOrWhiteSpace(ctx.App.Mt32RomFolder))
        {
            ini.Set("mt32", "romdir", ctx.App.Mt32RomFolder!);
        }

        if (!string.IsNullOrWhiteSpace(ctx.App.SoundFont))
        {
            ini.Set("fluidsynth", "soundfont", ctx.App.SoundFont!);
        }

        if (!s.PcSpeaker)
        {
            ini.Set("speaker", "pcspeaker", "off");
        }

        // --- Input -------------------------------------------------------------------------
        ini.Set("mouse", "mouse_capture", s.MouseCapture);
        ini.Set("mouse", "mouse_sensitivity", Math.Clamp(s.MouseSensitivity, 1, 999));

        // --- Extras ------------------------------------------------------------------------
        ini.Set("voodoo", "voodoo", s.Voodoo);
        if (ctx.CaptureDir is not null)
        {
            ini.Set("capture", "capture_dir", ctx.CaptureDir);
        }

        return ini;
    }

    private static IniDocument BuildDosBoxX(Context ctx)
    {
        var s = ctx.Settings;
        var ini = new IniDocument();
        ini.Set("sdl", "fullscreen", s.Fullscreen);
        ini.Set("sdl", "fullresolution", "desktop");
        ini.Set("sdl", "output", s.Shader is "sharp" or "nearest" ? "openglpp" : "opengl");
        ini.Set("sdl", "autolock", s.MouseCapture != "seamless" && s.MouseCapture != "nomouse");
        ini.Set("sdl", "sensitivity", Math.Clamp(s.MouseSensitivity, 1, 1000));
        if (ctx.MapperFile is not null)
        {
            ini.Set("sdl", "mapperfile", ctx.MapperFile);
        }

        ini.Set("render", "aspect", s.AspectCorrection is not ("off" or "square-pixels" or "stretch"));
        ini.Set("dosbox", "machine", MapMachineForLegacy(s.Machine, allowAll: true));
        ini.Set("dosbox", "memsize", Math.Clamp(s.MemoryMb, 1, 512));
        if (ctx.App.QuietStartup)
        {
            ini.Set("dosbox", "fastbioslogo", true);
            ini.Set("dosbox", "startbanner", false);
        }

        // Long file names let DOSBox-X reach folders with names longer than 8.3.
        ini.Set("dos", "lfn", true);
        ini.Set("cpu", "core", s.CpuCore);
        ini.Set("cpu", "cputype", s.CpuType is "auto" ? "auto" : s.CpuType);
        ini.Set("cpu", "cycles", LegacyCycles(ctx));
        ini.Set("sblaster", "sbtype", s.SoundBlaster == "ess" ? "ess688" : s.SoundBlaster);
        ini.Set("gus", "gus", s.GravisUltrasound);
        ini.Set("midi", "mididevice", s.MidiDevice switch
        {
            "mt32" => "mt32",
            "fluidsynth" => "fluidsynth",
            "none" => "none",
            _ => "default", // host MIDI port
        });
        if (!string.IsNullOrWhiteSpace(ctx.App.Mt32RomFolder))
        {
            ini.Set("midi", "mt32.romdir", ctx.App.Mt32RomFolder!);
        }

        if (!string.IsNullOrWhiteSpace(ctx.App.SoundFont))
        {
            ini.Set("midi", "fluid.soundfont", ctx.App.SoundFont!);
        }

        ini.Set("speaker", "pcspeaker", s.PcSpeaker);
        ini.Set("voodoo", "voodoo_card", s.Voodoo ? "auto" : "false");
        if (ctx.CaptureDir is not null)
        {
            ini.Set("dosbox", "captures", ctx.CaptureDir);
        }

        return ini;
    }

    private static IniDocument BuildClassic(Context ctx)
    {
        var s = ctx.Settings;
        var ini = new IniDocument();
        ini.Set("sdl", "fullscreen", s.Fullscreen);
        ini.Set("sdl", "fullresolution", "desktop");
        ini.Set("sdl", "output", "opengl");
        ini.Set("sdl", "autolock", s.MouseCapture != "seamless" && s.MouseCapture != "nomouse");
        ini.Set("sdl", "sensitivity", Math.Clamp(s.MouseSensitivity, 1, 1000));
        if (ctx.MapperFile is not null)
        {
            ini.Set("sdl", "mapperfile", ctx.MapperFile);
        }

        ini.Set("render", "aspect", s.AspectCorrection is not ("off" or "square-pixels" or "stretch"));
        ini.Set("render", "scaler", "normal2x");
        ini.Set("dosbox", "machine", MapMachineForLegacy(s.Machine, allowAll: false));
        ini.Set("dosbox", "memsize", Math.Clamp(s.MemoryMb, 1, 63));
        if (ctx.CaptureDir is not null)
        {
            ini.Set("dosbox", "captures", ctx.CaptureDir);
        }

        ini.Set("cpu", "core", s.CpuCore == "dynamic" || s.CpuCore == "normal" || s.CpuCore == "simple" ? s.CpuCore : "auto");
        ini.Set("cpu", "cputype", s.CpuType switch
        {
            "386" or "386_fast" => "386",
            "486" => "486_slow",
            "pentium" or "pentium_mmx" => "pentium_slow",
            _ => "auto",
        });
        ini.Set("cpu", "cycles", LegacyCycles(ctx));
        ini.Set("sblaster", "sbtype", s.SoundBlaster is "ess" ? "sb16" : s.SoundBlaster);
        ini.Set("gus", "gus", s.GravisUltrasound);
        ini.Set("midi", "mididevice", "default");
        ini.Set("speaker", "pcspeaker", s.PcSpeaker);
        return ini;
    }

    private static string LegacyCycles(Context ctx) =>
        ctx.Settings.CpuSpeed == CpuSpeedMode.Max ? "max"
        : FixedCycles(ctx) is int cycles ? "fixed " + cycles
        : "auto";

    /// <summary>
    /// The fixed speed to emulate, or null to let the engine decide. Era mode uses the PC of the game's
    /// release year and falls back to the engine default when the year is unknown.
    /// </summary>
    public static int? FixedCycles(Context ctx) => FixedCycles(ctx.Settings, ctx.Game.Year);

    public static int? FixedCycles(GameSettings s, int? year) => s.CpuSpeed switch
    {
        CpuSpeedMode.Fixed => Math.Max(100, s.FixedCycles),
        CpuSpeedMode.Era => PcEras.ForYear(year)?.Cycles,
        _ => null,
    };

    private static string MapMachineForLegacy(string machine, bool allowAll) => machine switch
    {
        "svga_s3" or "svga_et3000" or "svga_et4000" or "svga_paradise" or "vesa_nolfb" or "ega" or "cga" or "tandy" or "pcjr" or "hercules" => machine,
        "cga_mono" => allowAll ? "cga_mono" : "cga",
        _ => "svga_s3",
    };
}
