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

    /// <summary>Applies photon shot noise to an already exposed radiometric sample: a real
    /// sensor reports a discrete photon count per photosite, and Poisson statistics make
    /// that count's standard deviation grow with the square root of the signal itself
    /// (<see cref="ThinLensCamera.SensorNoiseAmount"/> is the proportionality constant —
    /// see its own doc comment for why dark-current/read noise, which is
    /// signal-independent, is deliberately not modeled as a separate term).
    /// <paramref name="standardNormalSample"/> is a caller-supplied $\mathcal{N}(0,1)$ draw, kept
    /// explicit rather than sourced internally so this stays a deterministic pure function
    /// (<c>spectral_resolve.glsl</c> derives its own per-pixel/per-frame hash-based draws —
    /// one independently per dispersion tap, so the combined red/green/blue output shows
    /// per-channel color grain even though a single call here only perturbs luminance and
    /// rescales X/Y/Z uniformly, the same chromaticity-preserving trick <see
    /// cref="ApplyExposureAndToneMap"/>'s own tone-map ratio uses). The noisy luminance is
    /// clamped to >= 0 (a photon count can't go negative). No-op when
    /// <paramref name="sensorNoiseAmount"/> &lt;= 0 (the default, ideal noiseless sensor)
    /// or the input has no luminance to begin with.</summary>
    public static CieXyz ApplySensorNoise(
        CieXyz exposed,
        double sensorNoiseAmount,
        double standardNormalSample
    )
    {
        if (sensorNoiseAmount <= 0.0 || exposed.Y <= 0.0)
            return exposed;

        var sigma = sensorNoiseAmount * Math.Sqrt(exposed.Y);
        var noisyLuminance = Math.Max(exposed.Y + sigma * standardNormalSample, 0.0);
        return exposed * (noisyLuminance / exposed.Y);
    }

    /// <summary>Applies exposure and radiometric vignetting, then photon shot noise (<see
    /// cref="ApplySensorNoise"/>), then a luminance-preserving tone map: the mapped/actual
    /// luminance ratio scales all three XYZ components uniformly (the original Reinhard
    /// photographic-tone-reproduction technique of tone-mapping luminance and rescaling
    /// color to match), so chromaticity survives HDR compression unchanged.
    /// <paramref name="vignetting"/> (see <see cref="ThinLensCamera.NaturalVignetting"/>)
    /// MUST be folded in here, before tone mapping/the sRGB OETF — it's a radiometric
    /// (linear-light) falloff, and multiplying it onto an already tone-mapped/gamma-encoded
    /// color would be dimensionally wrong. Sensor noise is likewise added to the linear,
    /// pre-tonemap signal for the same reason: it's what a real sensor's photosite actually
    /// captures, before any of this pipeline's tone compression. Zero/negative luminance
    /// (after noise) maps to <see cref="CieXyz.Zero"/>.</summary>
    public static CieXyz ApplyExposureAndToneMap(
        CieXyz xyz,
        double exposure,
        ToneMapOperator toneMapper = ToneMapOperator.Reinhard,
        double vignetting = 1.0,
        double sensorNoiseAmount = 0.0,
        double standardNormalSample = 0.0
    )
    {
        var exposed = xyz * (exposure * vignetting);
        exposed = ApplySensorNoise(exposed, sensorNoiseAmount, standardNormalSample);
        var luminance = exposed.Luminance;
        if (luminance <= 0.0)
            return CieXyz.Zero;

        var mapped = ToneMapping.Apply(luminance, toneMapper);
        return exposed * (mapped / luminance);
    }

    /// <summary>Full resolve chain: exposure + vignetting → sensor noise → tone-map →
    /// linear sRGB → OETF — the single place CIE XYZ radiometric values become an [0, 1]
    /// display color.</summary>
    public static Vector3 Resolve(
        CieXyz xyz,
        double exposure,
        ToneMapOperator toneMapper = ToneMapOperator.Reinhard,
        double vignetting = 1.0,
        double sensorNoiseAmount = 0.0,
        double standardNormalSample = 0.0
    ) =>
        OetfSrgb(
            LinearSrgbFromXyz(
                ApplyExposureAndToneMap(
                    xyz,
                    exposure,
                    toneMapper,
                    vignetting,
                    sensorNoiseAmount,
                    standardNormalSample
                )
            )
        );

    /// <summary>Default dither amplitude: one code step of an 8-bit UNORM framebuffer
    /// (1/255), the common case for the default (window) framebuffer this pass writes.</summary>
    public const double DefaultDitherAmount = 1.0 / 255.0;

    /// <summary>Ordered-dither offset applied to an already OETF-encoded display color,
    /// immediately before it is quantized to a fixed-point framebuffer — the last step in
    /// the resolve chain, after everything in <see cref="Resolve"/>. Without it, a smooth
    /// tone-mapped gradient collapses into visible flat bands wherever it crosses one of
    /// the framebuffer's fixed quantization steps (1/255 apart for 8-bit UNORM); adding
    /// independent uniform noise in $\pm 0.5$ output codes (rectangular-PDF dithering)
    /// before rounding turns that hard banding into fine, uncorrelated grain instead —
    /// still one quantization step of error per pixel, but spatially/temporally
    /// decorrelated so the eye integrates it away rather than perceiving a contour line.
    /// <paramref name="uniformSample01"/> is a caller-supplied per-channel $\mathcal{U}(0,1)$ draw
    /// (see <see cref="ApplySensorNoise"/>'s doc comment for why randomness stays an
    /// explicit parameter of this pure function, not something it sources itself — the
    /// shader derives its own per-pixel/per-frame hash-based draws). Result is clamped back
    /// to [0, 1].</summary>
    public static Vector3 Dither(
        Vector3 displayColor,
        Vector3 uniformSample01,
        double ditherAmount = DefaultDitherAmount
    )
    {
        var offset = (uniformSample01 - new Vector3(0.5f)) * (float)ditherAmount;
        return Vector3.Clamp(displayColor + offset, Vector3.Zero, Vector3.One);
    }
}
