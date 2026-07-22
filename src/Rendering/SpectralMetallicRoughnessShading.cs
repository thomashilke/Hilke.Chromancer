using System;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// GL-free reference implementation of the per-band metallic-roughness (glTF 2.0-style)
/// BRDF <see cref="MetallicRoughnessMaterial"/>'s fragment shader
/// (<c>assets/shaders/metallic_roughness.glsl</c>) evaluates once per pixel: a
/// Cook-Torrance GGX specular lobe (<see cref="MicrofacetDistribution"/>'s D and separable
/// Smith G, same building blocks <see cref="MicrofacetBrdf"/> uses) combined with an
/// energy-conserving Lambertian diffuse lobe, mixed by <c>metallic</c> and a Schlick
/// Fresnel approximation — <c>F0 = mix(0.04, baseColor, metallic)</c>, <c>F = F0 + (1 -
/// F0) * (1 - cosThetaIH)^5</c> — per the glTF 2.0 "Metal/Roughness Material" spec, rather
/// than <see cref="MicrofacetBrdf"/>'s exact <see cref="Fresnel.Spectral"/> (which needs a
/// full complex IOR most artist-authored base colors don't have). Kept independent of any
/// GL type so the physics is unit-testable without a graphics context, same rationale as
/// <see cref="SpectralLambertianShading"/>.
/// </summary>
public static class SpectralMetallicRoughnessShading
{
    private const double DielectricF0 = 0.04;

    public static CieXyz Shade(
        SpectralDistribution illuminant,
        SpectralDistribution baseColor,
        double metallic,
        double roughness,
        Vector3 lightDirection,
        Vector3 viewDirection,
        Vector3 normal,
        ColorMatchingFunctions cmf
    )
    {
        if (illuminant.Range != baseColor.Range || illuminant.Range != cmf.Range)
            throw new ArgumentException(
                "illuminant, baseColor and cmf must share the same SpectralRange."
            );
        if (metallic is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(nameof(metallic), "metallic must be in [0, 1].");
        if (roughness is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(
                nameof(roughness),
                "roughness must be in [0, 1]."
            );

        var range = illuminant.Range;
        var cosThetaI = Vector3.Dot(lightDirection, normal);
        var cosThetaO = Vector3.Dot(viewDirection, normal);
        if (cosThetaI <= 0.0 || cosThetaO <= 0.0)
            return CieXyz.Zero;

        var wm = lightDirection + viewDirection;
        if (wm.LengthSquared() < 1e-12f)
            return CieXyz.Zero;
        wm = Vector3.Normalize(wm);

        var cosThetaM = Math.Clamp((double)Vector3.Dot(wm, normal), -1.0, 1.0);
        var cosThetaIH = Math.Clamp((double)Vector3.Dot(lightDirection, wm), 0.0, 1.0);

        var alpha = Math.Max(roughness * roughness, MicrofacetBrdf.MinAlpha);
        var d = MicrofacetDistribution.D(MicrofacetDistributionType.Ggx, cosThetaM, alpha);
        var g = MicrofacetDistribution.G(
            MicrofacetDistributionType.Ggx,
            cosThetaI,
            cosThetaO,
            alpha
        );
        var schlick = Math.Pow(1.0 - cosThetaIH, 5.0);

        var samples = new double[range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
        {
            var f0 = DielectricF0 + (baseColor[i] - DielectricF0) * metallic; // mix(0.04, baseColor, metallic)
            var fresnel = f0 + (1.0 - f0) * schlick;

            var diffuse = (1.0 - fresnel) * (1.0 - metallic) * baseColor[i] / Math.PI;
            var specular = fresnel * d * g / (4.0 * cosThetaI * cosThetaO);

            samples[i] = illuminant[i] * (diffuse + specular) * cosThetaI;
        }

        var outgoingRadiance = new SpectralDistribution(range, samples);
        return cmf.Integrate(outgoingRadiance);
    }
}
