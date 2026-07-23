using System;
using System.Collections.Generic;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// One point on a principal-plane BRDF sweep: a signed view-elevation angle (see <see
/// cref="PrincipalPlaneSweep"/> for the sign convention) plus the measured/model luminance
/// at that direction. <see cref="PhysicallyExactLuminance"/> is <c>null</c> when the
/// material has no <see cref="ComplexIor"/> preset (mirrors <see
/// cref="BrdfComparisonRow"/>'s IOR-only metrics).
/// </summary>
public sealed record PrincipalPlaneSample(
    double AngleDeg,
    double MerlLuminance,
    double ShaderMirrorLuminance,
    double? PhysicallyExactLuminance
);

/// <summary>
/// A classic BRDF "principal-plane" sweep (Ngan et al. 2005 style): the view direction
/// stays in the plane containing the incident direction and the macro-surface normal, its
/// elevation varying continuously across the hemisphere for one fixed incident elevation.
/// <see cref="PrincipalPlaneSample.AngleDeg"/>'s sign encodes which azimuthal half of that
/// plane the view direction is in: negative angles are the "backscatter" half (view azimuth
/// == light azimuth), so angle == -<see cref="IncidentElevationDeg"/> is the exact
/// retroreflection direction (wo == wi); positive angles are the "specular" half (view
/// azimuth opposite the light's), so angle == +<see cref="IncidentElevationDeg"/> is the
/// exact mirror-reflection direction — the two most diagnostic points on the sweep for a
/// glossy metal.
/// </summary>
public sealed record PrincipalPlaneSweep(
    double IncidentElevationDeg,
    IReadOnlyList<PrincipalPlaneSample> Samples
);

/// <summary>
/// Computes <see cref="PrincipalPlaneSweep"/>s documenting how the implemented material
/// model deviates from a loaded <see cref="MerlBrdf"/> measurement across the hemisphere, at
/// a single fixed roughness (the report's per-material best-fit roughness) — a diagnostic
/// visualization, not an aggregate metric (that is <see cref="BrdfComparisonRow"/>'s job,
/// and this type computes nothing this class doesn't also independently recompute; it never
/// reuses a <see cref="BrdfComparisonRow"/> result). Reuses <see
/// cref="BrdfSampleSet.IncidentElevationsDeg"/> for the small, fixed set of incident angles
/// swept, but samples the view elevation far more finely (1 degree steps) than <see
/// cref="BrdfSampleSet"/>'s coarse RMSE-aggregation grid, since a smooth curve — not a
/// hemisphere-average — is the point here.
/// </summary>
public static class PrincipalPlaneComparison
{
    private const double AngleStepDeg = 1.0;
    private const double MaxAngleDeg = 89.0;

    // Rec. 709/sRGB luma weights -- the Y row of the same primaries
    // Rendering.SpectralResolve.LinearSrgbFromXyz targets, so this recombines a linear-RGB
    // triple (MERL's own, or one already produced via that same matrix) back into a single
    // scalar luminance for a legible per-angle plot, without re-deriving a separate CIE Y
    // integral for the MERL side (which has no spectral representation to integrate).
    private const double LumaR = 0.2126;
    private const double LumaG = 0.7152;
    private const double LumaB = 0.0722;

    /// <summary>
    /// One sweep per <see cref="BrdfSampleSet.IncidentElevationsDeg"/> entry. <paramref
    /// name="shaderBaseColor"/> is the base color fed to <see
    /// cref="SpectralMetallicRoughnessShading.Shade"/> for the "implemented" (production
    /// shader-mirror) curve — pass the material's real IOR-derived base color when
    /// available, else its RGB-upsampled estimate, matching <see
    /// cref="BrdfComparisonRow"/>'s own best-available-color choice. <paramref name="ior"/>
    /// additionally unlocks the physically-exact (<see cref="MicrofacetBrdf"/>, full complex
    /// Fresnel) curve when non-null.
    /// </summary>
    public static IReadOnlyList<PrincipalPlaneSweep> Compute(
        MerlBrdf merlBrdf,
        SpectralDistribution shaderBaseColor,
        ComplexIor? ior,
        double roughness,
        ColorMatchingFunctions cmf,
        SpectralDistribution flatIlluminant
    )
    {
        var n = Vector3.UnitY;
        MicrofacetBrdf? microfacetBrdf = ior.HasValue
            ? new MicrofacetBrdf(MicrofacetDistributionType.Ggx, roughness, ior.Value)
            : null;

        var sweeps = new List<PrincipalPlaneSweep>(BrdfSampleSet.IncidentElevationsDeg.Length);
        foreach (var thetaIDeg in BrdfSampleSet.IncidentElevationsDeg)
        {
            var thetaI = thetaIDeg * Math.PI / 180.0;
            var wi = new Vector3((float)Math.Sin(thetaI), (float)Math.Cos(thetaI), 0f);

            var samples = new List<PrincipalPlaneSample>
            {
                EvaluateAt(
                    0.0,
                    wi,
                    n,
                    merlBrdf,
                    shaderBaseColor,
                    microfacetBrdf,
                    roughness,
                    cmf,
                    flatIlluminant
                ),
            };
            for (var thetaODeg = AngleStepDeg; thetaODeg <= MaxAngleDeg; thetaODeg += AngleStepDeg)
            {
                samples.Add(
                    EvaluateAt(
                        -thetaODeg,
                        wi,
                        n,
                        merlBrdf,
                        shaderBaseColor,
                        microfacetBrdf,
                        roughness,
                        cmf,
                        flatIlluminant
                    )
                );
                samples.Add(
                    EvaluateAt(
                        thetaODeg,
                        wi,
                        n,
                        merlBrdf,
                        shaderBaseColor,
                        microfacetBrdf,
                        roughness,
                        cmf,
                        flatIlluminant
                    )
                );
            }

            samples.Sort((a, b) => a.AngleDeg.CompareTo(b.AngleDeg));
            sweeps.Add(new PrincipalPlaneSweep(thetaIDeg, samples));
        }

        return sweeps;
    }

    // signedAngleDeg < 0 -> dPhi = 0 (backscatter half); > 0 -> dPhi = 180 (specular half);
    // == 0 -> dPhi is irrelevant (wo == n exactly regardless of azimuth).
    private static PrincipalPlaneSample EvaluateAt(
        double signedAngleDeg,
        Vector3 wi,
        Vector3 n,
        MerlBrdf merlBrdf,
        SpectralDistribution shaderBaseColor,
        MicrofacetBrdf? microfacetBrdf,
        double roughness,
        ColorMatchingFunctions cmf,
        SpectralDistribution flatIlluminant
    )
    {
        var thetaO = Math.Abs(signedAngleDeg) * Math.PI / 180.0;
        var dPhi = signedAngleDeg < 0.0 ? 0.0 : Math.PI;
        var wo = new Vector3(
            (float)(Math.Sin(thetaO) * Math.Cos(dPhi)),
            (float)Math.Cos(thetaO),
            (float)(Math.Sin(thetaO) * Math.Sin(dPhi))
        );

        var merl = merlBrdf.Evaluate(wi, wo, n);
        var merlLuminance = Luminance(merl.R, merl.G, merl.B);

        var shaderXyz = SpectralMetallicRoughnessShading.Shade(
            flatIlluminant,
            shaderBaseColor,
            metallic: 1.0,
            roughness,
            wi,
            wo,
            n,
            cmf
        );
        var shaderRgb = SpectralResolve.LinearSrgbFromXyz(
            ReflectanceRgb.NormalizeRadiometricXyz(shaderXyz, cmf)
        );
        var cosThetaI = Vector3.Dot(wi, n);
        // Shade(...) returns outgoing radiance = reflectance * flatIlluminant(==1) *
        // cosThetaI, integrated per band and normalized back to the reflectance-scale
        // convention (see NormalizeRadiometricXyz); dividing the remaining cosThetaI
        // factor back out recovers a raw reflectance-domain luminance directly comparable
        // to MERL's own (unweighted) f_r value -- the same quantity
        // BrdfComparisonRow.BrdfRmse/LowRmse compare against.
        var shaderLuminance = Luminance(shaderRgb.X, shaderRgb.Y, shaderRgb.Z) / cosThetaI;

        double? physicallyExactLuminance = null;
        if (microfacetBrdf is not null)
        {
            var reflectance = microfacetBrdf.Value.Evaluate(wi, wo, n);
            var modelRgb = ReflectanceRgb.ToLinearRgb(reflectance, cmf);
            physicallyExactLuminance = Luminance(modelRgb.X, modelRgb.Y, modelRgb.Z);
        }

        return new PrincipalPlaneSample(
            signedAngleDeg,
            merlLuminance,
            shaderLuminance,
            physicallyExactLuminance
        );
    }

    private static double Luminance(double r, double g, double b) =>
        LumaR * r + LumaG * g + LumaB * b;
}
