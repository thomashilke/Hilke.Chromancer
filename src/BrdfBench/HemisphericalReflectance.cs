using System;
using System.Numerics;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// Derives a representative near-normal-incidence RGB reflectance directly from a loaded
/// <see cref="MerlBrdf"/> — the "supersampled [upsampled] from RGB color data" fallback used
/// as the base color for every material (both IOR-backed and RGB-only). A genuine (if
/// coarse) numeric hemispherical-directional-reflectance integral, not a single raw sample:
/// sampling the raw BRDF value at or near the specular peak directly (e.g. at wi == wo == n)
/// would return a value dominated by the roughness-dependent NDF term, not the material's
/// actual F0 color, so a proper solid-angle-weighted integral over the outgoing hemisphere
/// at a fixed near-normal incident angle is used instead. Deliberately reuses
/// <see cref="BrdfSampleSet"/>'s existing 17x12-point grid at a single incident elevation
/// rather than introducing a second, denser quadrature — a coarse, reproducible estimate
/// appropriate for a comparison tool, not a converged integral.
/// </summary>
public static class HemisphericalReflectance
{
    private static readonly double DThetaORad = 5.0 * Math.PI / 180.0; // BrdfSampleSet.ViewElevationsDeg's fixed 5deg step
    private static readonly double DPhiRad = 30.0 * Math.PI / 180.0; // BrdfSampleSet.AzimuthDeltasDeg's fixed 30deg step

    public static (double R, double G, double B) Estimate(MerlBrdf merl)
    {
        var thetaI = BrdfSampleSet.IncidentElevationsDeg[0] * Math.PI / 180.0; // 15deg -- smallest ("most near-normal") incident elevation already in the grid
        var wi = new Vector3((float)Math.Sin(thetaI), (float)Math.Cos(thetaI), 0f);
        var n = Vector3.UnitY;
        double sumR = 0.0,
            sumG = 0.0,
            sumB = 0.0;

        foreach (var thetaODeg in BrdfSampleSet.ViewElevationsDeg)
        {
            var thetaO = thetaODeg * Math.PI / 180.0;
            var cosThetaO = Math.Cos(thetaO);
            var sinThetaO = Math.Sin(thetaO);
            foreach (var dPhiDeg in BrdfSampleSet.AzimuthDeltasDeg)
            {
                var dPhi = dPhiDeg * Math.PI / 180.0;
                var wo = new Vector3(
                    (float)(sinThetaO * Math.Cos(dPhi)),
                    (float)cosThetaO,
                    (float)(sinThetaO * Math.Sin(dPhi))
                );
                var (r, g, b) = merl.Evaluate(wi, wo, n);

                // dw = sinThetaO dThetaO dPhi (spherical solid-angle element); f_r cosThetaO dw
                // integrated over the outgoing hemisphere approximates directional-hemispherical
                // reflectance rho(thetaI), which for a near-lossless metallic microfacet BRDF is
                // approximately the Fresnel F0 the glTF metallic-roughness base color needs.
                var weight = cosThetaO * sinThetaO * DThetaORad * DPhiRad;
                sumR += r * weight;
                sumG += g * weight;
                sumB += b * weight;
            }
        }

        return (sumR, sumG, sumB);
    }
}
