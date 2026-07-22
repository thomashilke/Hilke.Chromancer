using System;

namespace Hilke.Chromancer.Materials;

/// <summary>
/// Which statistical normal distribution function (NDF) models the microfacet population
/// — GGX (Trowbridge-Reitz) has heavier tails and is the de-facto default in modern
/// renderers; Beckmann is the classical Gaussian-slope model. Both are exposed so presets
/// can be compared side by side.
/// </summary>
public enum MicrofacetDistributionType
{
    Ggx,
    Beckmann,
}

/// <summary>
/// Normal distribution function (NDF) and Smith masking-shadowing terms for the two
/// standard microfacet models, per Walter et al. 2007 ("Microfacet Models for Refraction
/// through Rough Surfaces"). <c>alpha</c> is the roughness-squared remap
/// ($\alpha = \text{roughness}^2$) both models use to keep the roughness parameter
/// perceptually closer to linear; all angles are passed in as cosines already measured
/// against the macro-surface normal.
/// </summary>
public static class MicrofacetDistribution
{
    /// <summary>
    /// $D(m)$: probability density (per steradian) of a microfacet being oriented along the
    /// half-vector whose angle to the macro normal has cosine <paramref name="cosThetaM"/>.
    /// Normalized so that integrating $D(m)\cos\theta_m$ over the hemisphere equals 1.
    /// </summary>
    public static double D(MicrofacetDistributionType type, double cosThetaM, double alpha)
    {
        if (cosThetaM <= 0.0)
            return 0.0;

        return type switch
        {
            MicrofacetDistributionType.Ggx => Ggx(cosThetaM, alpha),
            MicrofacetDistributionType.Beckmann => Beckmann(cosThetaM, alpha),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
    }

    private static double Ggx(double cosThetaM, double alpha)
    {
        var alpha2 = alpha * alpha;
        var cos2 = cosThetaM * cosThetaM;
        var denom = cos2 * (alpha2 - 1.0) + 1.0;
        return alpha2 / (Math.PI * denom * denom);
    }

    private static double Beckmann(double cosThetaM, double alpha)
    {
        var alpha2 = alpha * alpha;
        var cos2 = cosThetaM * cosThetaM;
        var tan2ThetaM = (1.0 - cos2) / cos2;
        return Math.Exp(-tan2ThetaM / alpha2) / (Math.PI * alpha2 * cos2 * cos2);
    }

    /// <summary>
    /// Smith monodirectional masking/shadowing term $G_1$ for a single direction $v$, where
    /// <paramref name="cosThetaV"/> is $\cos(\text{angle between } v \text{ and the macro normal})$.
    /// </summary>
    public static double G1(MicrofacetDistributionType type, double cosThetaV, double alpha)
    {
        if (cosThetaV <= 0.0)
            return 0.0;

        var tan2ThetaV = (1.0 - cosThetaV * cosThetaV) / (cosThetaV * cosThetaV);
        if (tan2ThetaV <= 0.0)
            return 1.0;

        return type switch
        {
            MicrofacetDistributionType.Ggx => 2.0
                / (1.0 + Math.Sqrt(1.0 + alpha * alpha * tan2ThetaV)),
            MicrofacetDistributionType.Beckmann => BeckmannG1(alpha, tan2ThetaV),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };
    }

    private static double BeckmannG1(double alpha, double tan2ThetaV)
    {
        // Rational approximation to the exact (erf-based) Beckmann G1, from Walter et al.
        // 2007 eq. 27 — accurate to within ~1.5% and avoids evaluating erf.
        var a = 1.0 / (alpha * Math.Sqrt(tan2ThetaV));
        if (a >= 1.6)
            return 1.0;

        var a2 = a * a;
        return (3.535 * a + 2.181 * a2) / (1.0 + 2.276 * a + 2.577 * a2);
    }

    /// <summary>
    /// Separable Smith height-uncorrelated masking-shadowing: $G(i, o) = G_1(i)\, G_1(o)$.
    /// </summary>
    public static double G(
        MicrofacetDistributionType type,
        double cosThetaI,
        double cosThetaO,
        double alpha
    ) => G1(type, cosThetaI, alpha) * G1(type, cosThetaO, alpha);
}
