using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// Bridges between spectral reflectance and RGB, both directions, without ever introducing
/// illuminant color or spectral-upsampling error into the raw-BRDF comparison metrics.
/// </summary>
public static class ReflectanceRgb
{
    /// <summary>
    /// Normalizes a CIE XYZ tristimulus value produced by integrating a *radiometric*
    /// quantity (radiance, or reflectance times illuminant) against <paramref name="cmf"/>
    /// back into the "reflectance == 1 (white) -> Y == 1" convention every raw-BRDF
    /// comparison in this project uses. <see cref="ColorMatchingFunctions.Integrate"/>
    /// alone returns an un-normalized integral (Y is on the order of <see
    /// cref="ColorMatchingFunctions.YBar"/>'s own integral over the range, not 1, even for
    /// a flat-unit reflectance/illuminant input) -- exactly the right convention for <see
    /// cref="SpectralResolve"/>'s later exposure/tone-mapping step (deliberately the only
    /// place radiometric quantities become display colors, see that type's doc comment),
    /// but NOT directly comparable to a raw reflectance value (a MERL BRDF sample, or <see
    /// cref="ToLinearRgb"/>'s own output) without this normalization applied first. Every
    /// call site in this project that integrates a radiance-domain quantity (<see
    /// cref="Rendering.SpectralMetallicRoughnessShading.Shade"/>'s output, or <c>cmf.Integrate</c>
    /// applied directly to an outgoing-radiance spectrum) and then compares it against a
    /// reflectance-scale ground truth MUST route through this method first.
    /// </summary>
    public static CieXyz NormalizeRadiometricXyz(CieXyz xyz, ColorMatchingFunctions cmf) =>
        xyz * (1.0 / cmf.YBar.Integrate());

    /// <summary>
    /// Converts a spectral reflectance (unitless, not radiance) into a representative
    /// linear-RGB triple with no illuminant tint (equal-energy white reference), so the raw
    /// BRDF-value comparison never mixes in spectral-upsampling or illuminant-color error.
    /// Reuses <see cref="SpectralResolve.LinearSrgbFromXyz"/> rather than duplicating its
    /// matrix.
    /// </summary>
    public static Vector3 ToLinearRgb(SpectralDistribution reflectance, ColorMatchingFunctions cmf)
    {
        var xyz = NormalizeRadiometricXyz(cmf.Integrate(reflectance), cmf); // reflectance == 1 (white) -> Y == 1 exactly
        return SpectralResolve.LinearSrgbFromXyz(xyz);
    }

    /// <summary>
    /// Upsamples a clamped-to-[0,1] linear RGB reflectance estimate (<see
    /// cref="HemisphericalReflectance.Estimate"/>'s output) into a spectral base color via
    /// the existing Jakob-Hanika pipeline (<see cref="SpectralDistribution.FromRgb"/>), same
    /// call shape <c>Assets.SpectralImageSource</c> already uses for material textures. The
    /// input is already linear light (a physical reflectance integral, not an 8-bit
    /// sRGB-encoded pixel) — no gamma decode is applied.
    /// </summary>
    public static SpectralDistribution ToBaseColor(
        (double R, double G, double B) linearRgb,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution d65Illuminant
    ) =>
        SpectralDistribution.FromRgb(
            range,
            cmf,
            d65Illuminant,
            Math.Clamp(linearRgb.R, 0.0, 1.0),
            Math.Clamp(linearRgb.G, 0.0, 1.0),
            Math.Clamp(linearRgb.B, 0.0, 1.0)
        );
}
