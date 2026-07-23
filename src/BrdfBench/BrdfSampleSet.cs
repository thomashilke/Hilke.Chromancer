using System;
using System.Collections.Generic;
using System.Numerics;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// Fixed, non-configurable, non-random (wi, wo) direction-pair grid shared by every metric
/// in the report (raw-BRDF, render, and <see cref="HemisphericalReflectance"/>'s base-color
/// estimate) — deterministic and reproducible, not a fitting/optimization search. <see
/// cref="Generate"/> always yields directions above the macro-surface horizon (every angle
/// stays &lt;= 85 degrees), so the below-horizon branches in <see cref="MerlBrdf.Evaluate"/>/
/// <c>Materials.MicrofacetBrdf.Evaluate</c> exist for robustness/reuse, not because this
/// grid exercises them.
/// </summary>
public static class BrdfSampleSet
{
    public static readonly double[] IncidentElevationsDeg = { 15, 45, 75 };

    public static readonly double[] ViewElevationsDeg =
    {
        5,
        10,
        15,
        20,
        25,
        30,
        35,
        40,
        45,
        50,
        55,
        60,
        65,
        70,
        75,
        80,
        85,
    };

    public static readonly double[] AzimuthDeltasDeg =
    {
        0,
        30,
        60,
        90,
        120,
        150,
        180,
        210,
        240,
        270,
        300,
        330,
    };

    /// <summary>
    /// Yields all 3 * 17 * 12 = 612 (wi, wo) direction pairs, with n implicitly
    /// <see cref="Vector3.UnitY"/> for every pair (matching
    /// Materials.Tests.MicrofacetBrdfTests' n = Vector3.UnitY convention). wi's azimuth is
    /// fixed at 0; wo's azimuth is offset from it by each entry in
    /// <see cref="AzimuthDeltasDeg"/>. Iteration order: incident elevation outer, view
    /// elevation middle, azimuth delta inner.
    /// </summary>
    public static IEnumerable<(Vector3 Wi, Vector3 Wo)> Generate()
    {
        foreach (var thetaIDeg in IncidentElevationsDeg)
        {
            var thetaI = thetaIDeg * Math.PI / 180.0;
            var wi = new Vector3((float)Math.Sin(thetaI), (float)Math.Cos(thetaI), 0f);

            foreach (var thetaODeg in ViewElevationsDeg)
            {
                var thetaO = thetaODeg * Math.PI / 180.0;
                var cosThetaO = Math.Cos(thetaO);
                var sinThetaO = Math.Sin(thetaO);

                foreach (var dPhiDeg in AzimuthDeltasDeg)
                {
                    var dPhi = dPhiDeg * Math.PI / 180.0;
                    var wo = new Vector3(
                        (float)(sinThetaO * Math.Cos(dPhi)),
                        (float)cosThetaO,
                        (float)(sinThetaO * Math.Sin(dPhi))
                    );

                    yield return (wi, wo);
                }
            }
        }
    }
}
