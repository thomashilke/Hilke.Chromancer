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
///
/// For <see cref="MicrofacetDistributionType.Ggx"/>, setting <see
/// cref="MultiScatterCompensation"/> makes <see cref="Evaluate"/> also add a multi-scatter
/// energy-compensation lobe (Kulla &amp; Conty 2017; Turquin 2019 — see <see
/// cref="MicrofacetDistribution.Ess"/>'s remarks) that recovers the energy a
/// single-scattering microfacet BRDF loses to unmodeled inter-reflection between facets.
/// Off by default (pure single-scatter Cook-Torrance): the compensation is theoretically
/// correct for *aggregate* hemispherical energy (confirmed via a white-furnace test — see
/// <c>MicrofacetDistributionTests</c>) but was found, when validated against real
/// per-direction measurements (MERL BRDF database, via <c>src/BrdfBench</c>), to spread
/// the recovered energy as a near-uniform Lambertian-like floor that does *not* match how
/// real multi-scattered light stays concentrated near the specular direction — it measurably
/// worsens the point-sampled fit for every bulk metal in that database. It is better suited
/// to whole-hemisphere-integrated lighting (e.g. image-based/environment lighting) than
/// direct/punctual lights, hence opt-in rather than always-on.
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

    /// <summary>Whether <see cref="Evaluate"/> adds the Kulla &amp; Conty multi-scatter
    /// energy-compensation lobe — see this type's remarks for when that is (and is not)
    /// appropriate. Always <c>false</c> for <see cref="MicrofacetDistributionType.Beckmann"/>
    /// regardless of the constructor argument (no Beckmann compensation table exists).</summary>
    public bool MultiScatterCompensation { get; }

    /// <summary>
    /// The smallest alpha this model evaluates at. GGX/Beckmann's $D$ blows up as $\alpha \to 0$
    /// (the mirror limit is a Dirac delta, not representable by a finite NDF value); clamping
    /// keeps <see cref="Evaluate"/> finite for near-zero roughness instead of returning NaN/Inf.
    /// </summary>
    public const double MinAlpha = 1e-4;

    /// <summary>Hemispherical (cosine-weighted) average of the real spectral Fresnel
    /// reflectance, $F_{avg}(\lambda) = 2\int_0^1 F(\mu,\lambda)\,\mu\,d\mu$ — precomputed
    /// once at construction (see <see cref="BuildHemisphericalAverageFresnel"/>) only when
    /// <see cref="MultiScatterCompensation"/> is enabled, feeds the colored multi-scatter
    /// term $F_{ms}$ in <see cref="Evaluate"/>.
    /// </summary>
    private readonly SpectralDistribution _favg;

    public MicrofacetBrdf(
        MicrofacetDistributionType distribution,
        double roughness,
        ComplexIor ior,
        double incidentIor = 1.0,
        bool multiScatterCompensation = false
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
        MultiScatterCompensation =
            multiScatterCompensation && distribution == MicrofacetDistributionType.Ggx;
        _favg = MultiScatterCompensation
            ? BuildHemisphericalAverageFresnel(ior, incidentIor)
            : default;
    }

    /// <summary>
    /// Evaluates $f_r(\omega_i, \omega_o)$ per wavelength band: the standard Cook-Torrance
    /// microfacet term $\dfrac{D(m)\, G(i,o)\, F(\lambda)}{4 \cos\theta_i \cos\theta_o}$,
    /// plus (when <see cref="MultiScatterCompensation"/> is enabled) a multi-scatter
    /// energy-compensation lobe. <paramref name="wi"/>, <paramref name="wo"/>, <paramref
    /// name="n"/> are unit vectors sharing a frame (n = the macro-surface normal, both
    /// wi/wo pointing away from the surface toward the light and the viewer respectively).
    /// Returns 0 for any direction below the macro-surface horizon — this term models
    /// reflection only, not transmission.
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
        var singleScatter = fresnel * cookTorranceGeometry;
        if (!MultiScatterCompensation)
            return singleScatter;

        // Kulla & Conty 2017 multi-scatter energy compensation (see this type's remarks):
        // recovers the energy the single-scattering term above loses to unmodeled
        // inter-reflection between microfacets, as an extra uniformly-distributed lobe
        // sized by how much directional-hemispherical reflectance each of cosThetaI's and
        // cosThetaO's directions is individually missing (see Ess/Eavg's remarks).
        var essI = MicrofacetDistribution.Ess((double)cosThetaI, Alpha);
        var essO = MicrofacetDistribution.Ess((double)cosThetaO, Alpha);
        var eavg = MicrofacetDistribution.Eavg(Alpha);
        var oneMinusEavg = Math.Max(1e-4, 1.0 - eavg);
        var multiScatterShape = (1.0 - essI) * (1.0 - essO) / (Math.PI * oneMinusEavg);

        var samples = new double[range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
        {
            var favg = _favg[i];
            var fms = favg * favg * eavg / Math.Max(1e-4, 1.0 - (favg * (1.0 - eavg)));
            samples[i] = singleScatter[i] + (fms * multiScatterShape);
        }
        return new SpectralDistribution(range, samples);
    }

    /// <summary>
    /// Hemispherical (cosine-weighted) average of the real spectral Fresnel reflectance —
    /// $F_{avg}(\lambda) = 2\int_0^1 F(\mu,\lambda)\,\mu\,d\mu$ — via composite trapezoidal
    /// quadrature (cheap: <c>range.SampleCount * 33</c> <see cref="Fresnel.Reflectance"/>
    /// calls, done once per instance, only when <see cref="MultiScatterCompensation"/> is
    /// enabled). No closed form exists for the general complex-IOR case the way there is
    /// for Schlick's approximation (<see
    /// cref="Hilke.Chromancer.Rendering.SpectralMetallicRoughnessShading"/> uses that exact
    /// closed form, $F_{avg} = F_0 + (1-F_0)/21$, instead of this quadrature).
    /// </summary>
    private static SpectralDistribution BuildHemisphericalAverageFresnel(
        ComplexIor ior,
        double incidentIor
    )
    {
        const int quadratureSamples = 33;
        var range = ior.Range;
        var samples = new double[range.SampleCount];
        for (var band = 0; band < samples.Length; band++)
        {
            var sum = 0.0;
            for (var i = 0; i < quadratureSamples; i++)
            {
                var mu = (double)i / (quadratureSamples - 1);
                var weight = i == 0 || i == quadratureSamples - 1 ? 0.5 : 1.0;
                sum += Fresnel.Reflectance(incidentIor, ior[band], mu) * mu * weight;
            }
            var dMu = 1.0 / (quadratureSamples - 1);
            samples[band] = 2.0 * sum * dMu;
        }
        return new SpectralDistribution(range, samples);
    }
}
