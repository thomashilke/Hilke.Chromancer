using System;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// GL-free reference implementation of the per-band metallic-roughness (glTF 2.0-style)
/// BRDF <see cref="MetallicRoughnessMaterial"/>'s fragment shader
/// (<c>assets/shaders/metallic_roughness.glsl</c>) evaluates once per pixel: for
/// <c>facets: MicrofacetReflectanceType.Specular</c> (the default), a Cook-Torrance
/// GGX/Beckmann specular lobe (<see cref="MicrofacetDistribution"/>'s D and separable
/// Smith G, same building blocks <see cref="MicrofacetBrdf"/> uses) combined with an
/// energy-conserving Lambertian diffuse lobe, mixed by <c>metallic</c> and a Schlick
/// Fresnel approximation — <c>F0 = mix(0.04, baseColor, metallic)</c>, <c>F = F0 + (1 -
/// F0) * (1 - cosThetaIH)^5</c> — per the glTF 2.0 "Metal/Roughness Material" spec, rather
/// than <see cref="MicrofacetBrdf"/>'s exact <see cref="Fresnel.Spectral"/> (which needs a
/// full complex IOR most artist-authored base colors don't have). Optionally (see
/// <paramref name="multiScatterCompensation"/> on <see cref="Shade"/>) adds the same
/// Ggx-only multi-scatter energy-compensation lobe <see cref="MicrofacetBrdf"/> can (Kulla
/// &amp; Conty 2017 — see <see cref="MicrofacetDistribution.Ess"/>'s remarks, including
/// when that compensation is and is not appropriate), using Schlick's closed-form
/// hemispherical average $F_{avg} = F_0 + (1-F_0)/21$ in place of <see
/// cref="MicrofacetBrdf"/>'s numeric quadrature over the real Fresnel curve. For
/// <c>facets: MicrofacetReflectanceType.Lambertian</c>, evaluates <see
/// cref="OrenNayarDistribution.GeometricFactor"/> instead — a population of rough
/// Lambertian (not specular) facets, with no Fresnel response, specular lobe, metalness
/// axis, or multi-scatter compensation (<paramref name="metallic"/>, <paramref
/// name="distribution"/> and <paramref name="multiScatterCompensation"/> are all ignored
/// in that branch). Kept independent of any GL type so the physics is unit-testable
/// without a graphics context, same rationale as <see cref="SpectralLambertianShading"/>.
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
        ColorMatchingFunctions cmf,
        bool multiScatterCompensation = false,
        MicrofacetDistributionType distribution = MicrofacetDistributionType.Ggx,
        MicrofacetReflectanceType facets = MicrofacetReflectanceType.Specular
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

        if (facets == MicrofacetReflectanceType.Lambertian)
        {
            var geometricFactor = OrenNayarDistribution.GeometricFactor(
                lightDirection,
                viewDirection,
                normal,
                cosThetaI,
                cosThetaO,
                roughness
            );
            var lambertianSamples = new double[range.SampleCount];
            for (var i = 0; i < lambertianSamples.Length; i++)
            {
                var diffuse = baseColor[i] * geometricFactor / Math.PI;
                lambertianSamples[i] = illuminant[i] * diffuse * cosThetaI;
            }
            return cmf.Integrate(new SpectralDistribution(range, lambertianSamples));
        }

        var wm = lightDirection + viewDirection;
        if (wm.LengthSquared() < 1e-12f)
            return CieXyz.Zero;
        wm = Vector3.Normalize(wm);

        var cosThetaM = Math.Clamp((double)Vector3.Dot(wm, normal), -1.0, 1.0);
        var cosThetaIH = Math.Clamp((double)Vector3.Dot(lightDirection, wm), 0.0, 1.0);

        var alpha = Math.Max(roughness * roughness, MicrofacetBrdf.MinAlpha);
        var d = MicrofacetDistribution.D(distribution, cosThetaM, alpha);
        var g = MicrofacetDistribution.G(distribution, cosThetaI, cosThetaO, alpha);
        var schlick = Math.Pow(1.0 - cosThetaIH, 5.0);

        // Kulla & Conty 2017 multi-scatter energy compensation (see this type's remarks):
        // how much energy the single-scatter specular term below loses to unmodeled
        // inter-reflection between microfacets, recovered as an extra
        // uniformly-distributed lobe -- mirrors MicrofacetBrdf.Evaluate's matching term.
        // multiScatterShape stays 0 when disabled so the per-band loop below needs no
        // separate branch. Only defined for GGX (see MicrofacetBrdf's constructor doing
        // the same forcing) -- no Beckmann compensation table exists.
        var effectiveMultiScatterCompensation =
            multiScatterCompensation && distribution == MicrofacetDistributionType.Ggx;
        double multiScatterShape = 0.0;
        var eavg = 0.0;
        if (effectiveMultiScatterCompensation)
        {
            var essI = MicrofacetDistribution.Ess((double)cosThetaI, alpha);
            var essO = MicrofacetDistribution.Ess((double)cosThetaO, alpha);
            eavg = MicrofacetDistribution.Eavg(alpha);
            var oneMinusEavg = Math.Max(1e-4, 1.0 - eavg);
            multiScatterShape = (1.0 - essI) * (1.0 - essO) / (Math.PI * oneMinusEavg);
        }

        var samples = new double[range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
        {
            var f0 = DielectricF0 + (baseColor[i] - DielectricF0) * metallic; // mix(0.04, baseColor, metallic)
            var fresnel = f0 + (1.0 - f0) * schlick;
            var fms = 0.0;
            if (effectiveMultiScatterCompensation)
            {
                var favg = f0 + (1.0 - f0) / 21.0; // hemispherical average of Schlick Fresnel
                fms = favg * favg * eavg / Math.Max(1e-4, 1.0 - (favg * (1.0 - eavg)));
            }

            var diffuse = (1.0 - fresnel) * (1.0 - metallic) * baseColor[i] / Math.PI;
            var specular =
                (fresnel * d * g / (4.0 * cosThetaI * cosThetaO)) + (fms * multiScatterShape);

            samples[i] = illuminant[i] * (diffuse + specular) * cosThetaI;
        }

        var outgoingRadiance = new SpectralDistribution(range, samples);
        return cmf.Integrate(outgoingRadiance);
    }
}
