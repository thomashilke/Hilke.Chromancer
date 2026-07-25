using System;
using System.Numerics;

namespace Hilke.Chromancer.Materials;

/// <summary>
/// Oren &amp; Nayar's 1994 qualitative rough-diffuse reflectance model ("Generalization of
/// Lambert's Reflectance Model") -- the Lambertian-facet counterpart to
/// <see cref="MicrofacetDistribution"/>'s mirror-facet Cook-Torrance math: instead of a
/// statistical population of perfectly specular microfacets (<see cref="MicrofacetBrdf"/>),
/// this models a population of perfectly Lambertian microfacets whose slopes follow a
/// Gaussian distribution of standard deviation sigma (radians). <see cref="GeometricFactor"/>
/// is the closed-form single-scattering result of that derivation -- the dimensionless
/// factor a flat Lambertian BRDF (<c>albedo / pi</c>) gets multiplied by; it reduces to
/// exactly 1 at sigma = 0 (the pure Lambertian limit) and grows above 1 near grazing
/// retroreflection as roughness increases -- the qualitative "full Moon" brightening real
/// rough diffuse surfaces show that flat Lambertian shading misses entirely.
/// </summary>
public static class OrenNayarDistribution
{
    /// <summary>
    /// Maps the shared perceptual roughness parameter [0, 1] (same convention as
    /// <see cref="MicrofacetBrdf"/>'s constructor) to sigma in radians. Chosen so
    /// roughness = 0 gives sigma = 0 exactly (the pure Lambertian limit) and roughness = 1
    /// gives sigma = pi/2 (a physically extreme but still numerically well-behaved
    /// facet-slope spread -- A and B both stay finite and positive there).
    /// </summary>
    private static double SigmaFromRoughness(double roughness) => roughness * (Math.PI / 2.0);

    /// <summary>
    /// The Oren-Nayar geometric factor
    /// $A + B \max(0, \cos(\phi_i-\phi_o)) \sin\alpha \tan\beta$
    /// ($\alpha = \max(\theta_i,\theta_o)$, $\beta = \min(\theta_i,\theta_o)$), evaluated
    /// from unit vectors rather than explicit angles: <paramref name="wi"/>/<paramref
    /// name="wo"/>/<paramref name="n"/> share a frame (n = macro-surface normal, both
    /// wi/wo pointing away from the surface toward the light and the viewer respectively).
    /// <paramref name="cosThetaI"/>/<paramref name="cosThetaO"/> are the caller's
    /// already-computed <c>dot(wi, n)</c>/<c>dot(wo, n)</c> -- both required to be &gt; 0,
    /// the same precondition <see cref="MicrofacetBrdf.Evaluate"/>'s callers already
    /// satisfy. <paramref name="roughness"/> is in [0, 1] (see
    /// <see cref="SigmaFromRoughness"/>). Symmetric under swapping wi and wo (Helmholtz
    /// reciprocity).
    /// </summary>
    public static double GeometricFactor(
        Vector3 wi,
        Vector3 wo,
        Vector3 n,
        double cosThetaI,
        double cosThetaO,
        double roughness
    )
    {
        var sigma = SigmaFromRoughness(roughness);
        var sigma2 = sigma * sigma;
        var a = 1.0 - (0.5 * sigma2 / (sigma2 + 0.33));
        var b = 0.45 * sigma2 / (sigma2 + 0.09);

        var sinThetaI = Math.Sqrt(Math.Max(0.0, 1.0 - (cosThetaI * cosThetaI)));
        var sinThetaO = Math.Sqrt(Math.Max(0.0, 1.0 - (cosThetaO * cosThetaO)));

        double sinAlpha;
        double tanBeta;
        if (cosThetaI >= cosThetaO)
        {
            sinAlpha = sinThetaO;
            tanBeta = sinThetaI / cosThetaI;
        }
        else
        {
            sinAlpha = sinThetaI;
            tanBeta = sinThetaO / cosThetaO;
        }

        var wiPerp = wi - (n * (float)cosThetaI);
        var woPerp = wo - (n * (float)cosThetaO);
        var lenWiPerp = wiPerp.Length();
        var lenWoPerp = woPerp.Length();
        double cosPhiDiff =
            lenWiPerp > 1e-6f && lenWoPerp > 1e-6f
                ? Vector3.Dot(wiPerp, woPerp) / (lenWiPerp * lenWoPerp)
                : 0.0;

        return a + (b * Math.Max(0.0, cosPhiDiff) * sinAlpha * tanBeta);
    }
}
