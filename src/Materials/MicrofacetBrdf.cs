using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Materials;

/// <summary>
/// The macroscopic material layer: a standard statistical microfacet BRDF (GGX or
/// Beckmann NDF + Smith shadow-masking, per Walter et al. 2007) with per-wavelength-band
/// Fresnel reflectance driven by a spectral complex IOR. This is the baseline the
/// mesoscopic (resolved height/normal detail) and microscopic (wave-optics diffraction)
/// layers in the feature plan get compared against — same microfacet math, specialized
/// away from as those layers add resolved/wavelength-scale detail.
/// </summary>
public readonly struct MicrofacetBrdf
{
    /// <summary>Which NDF/masking model this instance uses.</summary>
    public MicrofacetDistributionType Distribution { get; }

    /// <summary>Roughness-squared remap ($\alpha = \text{roughness}^2$) fed to <see cref="MicrofacetDistribution"/>.</summary>
    public double Alpha { get; }

    /// <summary>Spectral complex IOR of the surface ($n(\lambda) + i k(\lambda)$); $k = 0$ models a dielectric.</summary>
    public ComplexIor Ior { get; }

    /// <summary>Real IOR of the medium the incident ray travels through (air $\approx 1$).</summary>
    public double IncidentIor { get; }

    /// <summary>
    /// The smallest alpha this model evaluates at. GGX/Beckmann's $D$ blows up as $\alpha \to 0$
    /// (the mirror limit is a Dirac delta, not representable by a finite NDF value); clamping
    /// keeps <see cref="Evaluate"/> finite for near-zero roughness instead of returning NaN/Inf.
    /// </summary>
    public const double MinAlpha = 1e-4;

    public MicrofacetBrdf(
        MicrofacetDistributionType distribution,
        double roughness,
        ComplexIor ior,
        double incidentIor = 1.0
    )
    {
        if (roughness is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(
                nameof(roughness),
                "roughness must be in [0, 1]."
            );
        if (incidentIor <= 0.0)
            throw new ArgumentOutOfRangeException(
                nameof(incidentIor),
                "incidentIor must be positive."
            );

        Distribution = distribution;
        Alpha = Math.Max(roughness * roughness, MinAlpha);
        Ior = ior;
        IncidentIor = incidentIor;
    }

    /// <summary>
    /// Evaluates $f_r(\omega_i, \omega_o)$ per wavelength band: $\dfrac{D(m)\, G(i,o)\, F(\lambda)}{4 \cos\theta_i \cos\theta_o}$,
    /// the standard Cook-Torrance microfacet BRDF. <paramref name="wi"/>,
    /// <paramref name="wo"/>, <paramref name="n"/> are unit vectors sharing a frame (n = the
    /// macro-surface normal, both wi/wo pointing away from the surface toward the light and
    /// the viewer respectively). Returns 0 for any direction below the macro-surface horizon
    /// — this term models reflection only, not transmission.
    /// </summary>
    public SpectralDistribution Evaluate(Vector3 wi, Vector3 wo, Vector3 n)
    {
        var range = Ior.Range;
        var cosThetaI = Vector3.Dot(wi, n);
        var cosThetaO = Vector3.Dot(wo, n);
        if (cosThetaI <= 0.0 || cosThetaO <= 0.0)
            return SpectralDistribution.Constant(range, 0.0);

        var wm = wi + wo;
        if (wm.LengthSquared() < 1e-12f)
            return SpectralDistribution.Constant(range, 0.0);
        wm = Vector3.Normalize(wm);

        var cosThetaM = Math.Clamp((double)Vector3.Dot(wm, n), -1.0, 1.0);
        var cosThetaIM = Math.Clamp((double)Vector3.Dot(wi, wm), 0.0, 1.0);

        var d = MicrofacetDistribution.D(Distribution, cosThetaM, Alpha);
        var g = MicrofacetDistribution.G(Distribution, cosThetaI, cosThetaO, Alpha);
        var cookTorranceGeometry = d * g / (4.0 * cosThetaI * cosThetaO);

        var fresnel = Fresnel.Spectral(IncidentIor, Ior, cosThetaIM);
        return fresnel * cookTorranceGeometry;
    }
}
