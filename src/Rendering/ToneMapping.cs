using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>Selectable tone-mapping operators for <see cref="SpectralResolve"/>/
/// <see cref="SensorResolve"/>/<see cref="SensorPass"/>, replacing the shading skeleton's
/// fixed clamp-then-OETF step with a real HDR → display compression curve.</summary>
public enum ToneMapOperator
{
    Reinhard,
    Aces,
}

/// <summary>
/// GL-free reference implementations of the tone-mapping curves
/// <see cref="SpectralResolve"/>/<see cref="SensorResolve"/> apply, each validated against
/// its published reference curve (feature plan: "each tone mapper reproduces its published
/// reference curve on a synthetic HDR test ramp"). Both curves map a non-negative scene-
/// referred luminance value to a display-referred value in [0, 1]; <see cref="SpectralResolve"/>
/// applies the mapped ratio uniformly across CIE XYZ (luminance-preserving tone mapping, per
/// the original Reinhard photographic tone reproduction operator) so chromaticity survives
/// the compression unchanged.
/// </summary>
public static class ToneMapping
{
    /// <summary>The classic (global, non-photographic) Reinhard operator, L_d = L / (1 + L)
    /// — Reinhard et al. 2002, "Photographic Tone Reproduction for Digital Images", eq. 3
    /// (simplified form with white point at infinity). Monotonically approaches 1 as L → ∞,
    /// never quite reaching it.</summary>
    public static double Reinhard(double luminance) =>
        luminance <= 0.0 ? 0.0 : luminance / (1.0 + luminance);

    /// <summary>Krzysztof Narkowicz's widely-used analytic fit to the ACES filmic reference
    /// tone curve ("ACES Filmic Tone Mapping Curve", 2016): (x(ax+b)) / (x(cx+d)+e) with
    /// a=2.51, b=0.03, c=2.43, d=0.59, e=0.14. Unlike Reinhard this saturates to exactly 1
    /// for large inputs (clamped below) rather than only asymptotically approaching it,
    /// matching ACES's filmic highlight rolloff.</summary>
    public static double Aces(double luminance)
    {
        if (luminance <= 0.0)
            return 0.0;

        const double a = 2.51;
        const double b = 0.03;
        const double c = 2.43;
        const double d = 0.59;
        const double e = 0.14;

        var mapped = (luminance * (a * luminance + b)) / (luminance * (c * luminance + d) + e);
        return Math.Clamp(mapped, 0.0, 1.0);
    }

    public static double Apply(double luminance, ToneMapOperator toneMapper) =>
        toneMapper switch
        {
            ToneMapOperator.Reinhard => Reinhard(luminance),
            ToneMapOperator.Aces => Aces(luminance),
            _ => throw new ArgumentOutOfRangeException(nameof(toneMapper)),
        };
}
