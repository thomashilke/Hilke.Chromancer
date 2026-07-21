using System;
using System.Numerics;
using Spectral;

namespace Rendering;

/// <summary>
/// GL-free reference implementation of the resolve step <see cref="SpectralResolvePass"/>'s
/// fragment shader performs per pixel: exposure, then CIE XYZ (D65-referenced) to linear
/// sRGB via the standard IEC 61966-2-1 primaries matrix, then the sRGB opto-electronic
/// transfer function (OETF). Per the feature plan, this is deliberately the *only* place
/// radiometric quantities become display colors. Kept independent of any GL type so the
/// matrix/OETF constants can be validated against the standard's defining property — the
/// CIE XYZ D65 white point maps to sRGB (1, 1, 1) — without a graphics context.
/// </summary>
public static class SpectralResolve
{
    /// <summary>CIE XYZ (D65 white point ≈ (0.9505, 1.0, 1.089)) → linear sRGB, IEC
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

    /// <summary>Full resolve chain: exposure → linear sRGB → OETF — the single place CIE
    /// XYZ radiometric values become an [0, 1] display color.</summary>
    public static Vector3 Resolve(CieXyz xyz, double exposure) =>
        OetfSrgb(LinearSrgbFromXyz(xyz * exposure));
}
