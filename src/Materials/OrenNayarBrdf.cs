using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Materials;

/// <summary>
/// The Lambertian-facet counterpart to <see cref="MicrofacetBrdf"/>: a population of
/// perfectly diffuse (not specular) microfacets, evaluated via Oren &amp; Nayar's 1994
/// closed-form single-scattering result (<see cref="OrenNayarDistribution.GeometricFactor"/>).
/// Unlike <see cref="MicrofacetBrdf"/>, this takes a real spectral <see cref="Albedo"/>
/// rather than a complex IOR -- a population of Lambertian facets has no Fresnel response,
/// so there is no specular lobe, no metalness axis, and no multi-scatter-compensation
/// concept to opt into.
/// </summary>
public readonly struct OrenNayarBrdf
{
    /// <summary>Perceptual roughness in [0, 1] -- see
    /// <see cref="OrenNayarDistribution.GeometricFactor"/>'s remarks for the sigma mapping.</summary>
    public double Roughness { get; }

    /// <summary>Per-band diffuse albedo, [0, 1] each band.</summary>
    public SpectralDistribution Albedo { get; }

    public OrenNayarBrdf(double roughness, SpectralDistribution albedo)
    {
        if (roughness is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(
                nameof(roughness),
                "roughness must be in [0, 1]."
            );

        Roughness = roughness;
        Albedo = albedo;
    }

    /// <summary>
    /// Evaluates $f_r(\omega_i, \omega_o) = \dfrac{\rho(\lambda)}{\pi}\big(A + B
    /// \max(0,\cos(\phi_i-\phi_o))\sin\alpha\tan\beta\big)$ per wavelength band.
    /// <paramref name="wi"/>/<paramref name="wo"/>/<paramref name="n"/> are unit vectors
    /// sharing a frame, same convention as <see cref="MicrofacetBrdf.Evaluate"/>. Returns 0
    /// for any direction at or below the macro-surface horizon.
    /// </summary>
    public SpectralDistribution Evaluate(Vector3 wi, Vector3 wo, Vector3 n)
    {
        var range = Albedo.Range;
        var cosThetaI = Vector3.Dot(wi, n);
        var cosThetaO = Vector3.Dot(wo, n);
        if (cosThetaI <= 0.0 || cosThetaO <= 0.0)
            return SpectralDistribution.Constant(range, 0.0);

        var geometricFactor = OrenNayarDistribution.GeometricFactor(
            wi,
            wo,
            n,
            cosThetaI,
            cosThetaO,
            Roughness
        );
        return Albedo * (geometricFactor / Math.PI);
    }
}
