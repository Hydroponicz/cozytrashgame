using Godot;

namespace CozyTrash;

public enum AaMode { Off, Fxaa, Smaa, Msaa4Smaa, Taa }

public enum UpscaleMode { Native, Fsr2NativeAa, Fsr2Quality, Fsr2Balanced, Fsr2Performance, Fsr1Quality }

/// <summary>
/// Anti-aliasing, upscaling and brightness. Godot 4.7 has FSR 1, FSR 2, TAA, MSAA,
/// FXAA and SMAA built in. DLSS isn't part of the engine.
/// </summary>
public static class GraphicsSettings
{
    public const float BaseExposure = 0.88f;

    public static readonly string[] AaNames =
    {
        "Off", "FXAA (fastest)", "SMAA", "MSAA 4x + SMAA (sharpest)", "TAA (smoothest)",
    };

    public static readonly string[] UpscaleNames =
    {
        "Off (native resolution)", "FSR 2 - Native AA (100%)", "FSR 2 - Quality (67%)",
        "FSR 2 - Balanced (59%)", "FSR 2 - Performance (50%)", "FSR 1 - Quality (77%)",
    };

    /// <summary>Set by Main so brightness changes can reach the WorldEnvironment.</summary>
    public static Environment Environment { get; set; }

    public static void Apply(Viewport vp, AaMode aa, UpscaleMode up)
    {
        if (vp == null) return;
        vp.Msaa3D = Viewport.Msaa.Disabled;
        vp.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        vp.UseTaa = false;
        vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
        vp.Scaling3DScale = 1f;

        switch (aa)
        {
            case AaMode.Fxaa: vp.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Fxaa; break;
            case AaMode.Smaa: vp.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Smaa; break;
            case AaMode.Msaa4Smaa:
                vp.Msaa3D = Viewport.Msaa.Msaa4X;
                vp.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Smaa;
                break;
            case AaMode.Taa: vp.UseTaa = true; break;
        }

        switch (up)
        {
            case UpscaleMode.Fsr2NativeAa: Fsr2(vp, 1f); break;
            case UpscaleMode.Fsr2Quality: Fsr2(vp, 0.67f); break;
            case UpscaleMode.Fsr2Balanced: Fsr2(vp, 0.59f); break;
            case UpscaleMode.Fsr2Performance: Fsr2(vp, 0.5f); break;
            case UpscaleMode.Fsr1Quality:
                vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Fsr;
                vp.Scaling3DScale = 0.77f;
                vp.FsrSharpness = 0.2f;
                break;
        }
    }

    static void Fsr2(Viewport vp, float scale)
    {
        // FSR 2 does its own temporal anti-aliasing, so TAA would be redundant.
        vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Fsr2;
        vp.Scaling3DScale = scale;
        vp.FsrSharpness = 0.2f; // 0 = sharpest, 2 = softest
        vp.UseTaa = false;
    }

    public static void ApplyBrightness(float brightness)
    {
        if (Environment != null) Environment.TonemapExposure = BaseExposure * brightness;
    }
}
