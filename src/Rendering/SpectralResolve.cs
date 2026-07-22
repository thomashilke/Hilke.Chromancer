using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// GL-free reference implementation of the resolve step <see cref="SpectralResolvePass"/>'s
/// fragment shader performs per pixel: exposure, then luminance-preserving tone mapping
/// (<see cref="ToneMapping"/>), then CIE XYZ (D65-referenced) to linear sRGB via the
/// standard IEC 61966-2-1 primaries matrix, then the sRGB opto-electronic transfer function
/// (OETF). Per the feature plan, this is deliberately the *only* place radiometric
/// quantities become display colors. Kept independent of any GL type so the matrix/OETF/
/// tone-map constants can be validated against known references — the CIE XYZ D65 white
/// point maps to sRGB (1, 1, 1); each tone mapper reproduces its published reference curve
/// — without a graphics context.
/// </summary>
public static class SpectralResolve
{
    /// <summary>CIE XYZ (D65 white point $\approx (0.9505, 1.0, 1.089)$) $\to$ linear sRGB, IEC
    /// 61966-2-1 primaries matrix.</summary>
    public static Vector3 LinearSrgbFromXyz(CieXyz xyz) =>
        new(
            (float)(3.2406 * xyz.X - 1.5372 * xyz.Y - 0.4986 * xyz.Z),
            (float)(-0.9689 * xyz.X + 1.8758 * xyz.Y + 0.0415 * xyz.Z),
            (float)(0.0557 * xyz.X - 0.2040 * xyz.Y + 1.0570 * xyz.Z)
        );

    /// <summary>The sRGB opto-electronic transfer function, applied per channel after
    /// clamping the linear input to [0, 1].</summary>
    public static float OetfSrgbChannel(float linear)
    {
        var c = Math.Clamp(linear, 0f, 1f);
        return c <= 0.0031308f ? 12.92f * c : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
    }

    public static Vector3 OetfSrgb(Vector3 linear) =>
        new(OetfSrgbChannel(linear.X), OetfSrgbChannel(linear.Y), OetfSrgbChannel(linear.Z));

    /// <summary>Applies exposure and radiometric vignetting, then a luminance-preserving
    /// tone map: the mapped/actual luminance ratio scales all three XYZ components
    /// uniformly (the original Reinhard photographic-tone-reproduction technique of
    /// tone-mapping luminance and rescaling color to match), so chromaticity survives HDR
    /// compression unchanged. <paramref name="vignetting"/> (see <see
    /// cref="ThinLensCamera.NaturalVignetting"/>) MUST be folded in here, before tone
    /// mapping/the sRGB OETF — it's a radiometric (linear-light) falloff, and multiplying
    /// it onto an already tone-mapped/gamma-encoded color would be dimensionally wrong.
    /// Zero/negative luminance maps to <see cref="CieXyz.Zero"/>.</summary>
    public static CieXyz ApplyExposureAndToneMap(
        CieXyz xyz,
        double exposure,
        ToneMapOperator toneMapper = ToneMapOperator.Reinhard,
        double vignetting = 1.0
    )
    {
        var exposed = xyz * (exposure * vignetting);
        var luminance = exposed.Luminance;
        if (luminance <= 0.0)
            return CieXyz.Zero;

        var mapped = ToneMapping.Apply(luminance, toneMapper);
        return exposed * (mapped / luminance);
    }

    /// <summary>Full resolve chain: exposure + vignetting → tone-map → linear sRGB → OETF —
    /// the single place CIE XYZ radiometric values become an [0, 1] display color.</summary>
    public static Vector3 Resolve(
        CieXyz xyz,
        double exposure,
        ToneMapOperator toneMapper = ToneMapOperator.Reinhard,
        double vignetting = 1.0
    ) =>
        OetfSrgb(LinearSrgbFromXyz(ApplyExposureAndToneMap(xyz, exposure, toneMapper, vignetting)));
}
