using System;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// One (material, roughness) row of the report: up to five independent RMSE metrics
/// comparing the renderer's metallic-roughness model against a loaded MERL BRDF sample,
/// accumulated over <see cref="BrdfSampleSet.Generate"/>'s fixed 612-pair direction grid.
/// The four IOR-only metrics (everything but <see cref="RgbBaseColorShaderRmse"/>) are
/// <see cref="double.NaN"/> when the material has no <see cref="ComplexIor"/> preset.
/// </summary>
public readonly struct BrdfComparisonRow
{
    public string Material { get; }
    public double Roughness { get; }

    /// <summary>Production-shader-mirror (<see cref="SpectralMetallicRoughnessShading.Shade"/>)
    /// vs MERL, using the RGB-upsampled base color. Computed for every material.</summary>
    public double RgbBaseColorShaderRmse { get; }

    /// <summary>Raw reflectance-value fidelity of the physically-exact layer (<see
    /// cref="MicrofacetBrdf"/>) vs MERL, no cosine/illuminant weighting. IOR-backed materials
    /// only.</summary>
    public double BrdfRmse { get; }

    /// <summary>Löw et al. weighted log-error (Bradley et al. 2016's comparison baseline),
    /// per color channel. IOR-backed materials only.</summary>
    public double LowRmse { get; }

    /// <summary>Same composition as <see cref="RgbBaseColorShaderRmse"/> but using the real
    /// IOR-derived (normal-incidence Fresnel) base color instead of the RGB-upsampled
    /// estimate. IOR-backed materials only.</summary>
    public double IorBaseColorShaderRmse { get; }

    /// <summary><see cref="MicrofacetBrdf"/>'s outgoing radiance vs MERL's, under the same
    /// flat illuminant. IOR-backed materials only.</summary>
    public double MicrofacetRenderRmse { get; }

    private BrdfComparisonRow(
        string material,
        double roughness,
        double rgbBaseColorShaderRmse,
        double brdfRmse,
        double lowRmse,
        double iorBaseColorShaderRmse,
        double microfacetRenderRmse
    )
    {
        Material = material;
        Roughness = roughness;
        RgbBaseColorShaderRmse = rgbBaseColorShaderRmse;
        BrdfRmse = brdfRmse;
        LowRmse = lowRmse;
        IorBaseColorShaderRmse = iorBaseColorShaderRmse;
        MicrofacetRenderRmse = microfacetRenderRmse;
    }

    public static BrdfComparisonRow Compute(
        string materialName,
        MerlBrdf merlBrdf,
        SpectralDistribution rgbBaseColor,
        ComplexIor? ior,
        SpectralDistribution? iorBaseColor,
        double roughness,
        ColorMatchingFunctions cmf,
        SpectralDistribution flatIlluminant
    )
    {
        var n = Vector3.UnitY;

        var rgbBaseColorShaderAcc = new RmseAccumulator();
        var brdfAcc = new RmseAccumulator();
        var lowAcc = new RmseAccumulator();
        var iorBaseColorShaderAcc = new RmseAccumulator();
        var microfacetRenderAcc = new RmseAccumulator();

        MicrofacetBrdf? microfacetBrdf = ior.HasValue
            ? new MicrofacetBrdf(MicrofacetDistributionType.Ggx, roughness, ior.Value)
            : null;

        foreach (var (wi, wo) in BrdfSampleSet.Generate())
        {
            var merl = merlBrdf.Evaluate(wi, wo, n);
            var cosThetaI = Vector3.Dot(wi, n);
            var cosThetaO = Vector3.Dot(wo, n);
            var sinThetaO = Math.Sqrt(Math.Max(0.0, 1.0 - cosThetaO * cosThetaO));
            var merlOutgoing = (
                R: merl.R * cosThetaI,
                G: merl.G * cosThetaI,
                B: merl.B * cosThetaI
            );

            var rgbXyz = SpectralMetallicRoughnessShading.Shade(
                flatIlluminant,
                rgbBaseColor,
                metallic: 1.0,
                roughness,
                wi,
                wo,
                n,
                cmf
            );
            var rgbRgb = SpectralResolve.LinearSrgbFromXyz(
                ReflectanceRgb.NormalizeRadiometricXyz(rgbXyz, cmf)
            );
            rgbBaseColorShaderAcc.Add(rgbRgb.X - merlOutgoing.R);
            rgbBaseColorShaderAcc.Add(rgbRgb.Y - merlOutgoing.G);
            rgbBaseColorShaderAcc.Add(rgbRgb.Z - merlOutgoing.B);

            if (!ior.HasValue || microfacetBrdf is null || iorBaseColor is null)
                continue;

            var reflectance = microfacetBrdf.Value.Evaluate(wi, wo, n);
            var modelRgb = ReflectanceRgb.ToLinearRgb(reflectance, cmf);

            brdfAcc.Add(modelRgb.X - merl.R);
            brdfAcc.Add(modelRgb.Y - merl.G);
            brdfAcc.Add(modelRgb.Z - merl.B);

            AddLowResidual(ref lowAcc, cosThetaI, sinThetaO, merl.R, modelRgb.X);
            AddLowResidual(ref lowAcc, cosThetaI, sinThetaO, merl.G, modelRgb.Y);
            AddLowResidual(ref lowAcc, cosThetaI, sinThetaO, merl.B, modelRgb.Z);

            var iorXyz = SpectralMetallicRoughnessShading.Shade(
                flatIlluminant,
                iorBaseColor.Value,
                metallic: 1.0,
                roughness,
                wi,
                wo,
                n,
                cmf
            );
            var iorRgb = SpectralResolve.LinearSrgbFromXyz(
                ReflectanceRgb.NormalizeRadiometricXyz(iorXyz, cmf)
            );
            iorBaseColorShaderAcc.Add(iorRgb.X - merlOutgoing.R);
            iorBaseColorShaderAcc.Add(iorRgb.Y - merlOutgoing.G);
            iorBaseColorShaderAcc.Add(iorRgb.Z - merlOutgoing.B);

            var outgoing = reflectance * flatIlluminant * cosThetaI;
            var microfacetXyz = ReflectanceRgb.NormalizeRadiometricXyz(
                cmf.Integrate(outgoing),
                cmf
            );
            var microfacetRgb = SpectralResolve.LinearSrgbFromXyz(microfacetXyz);
            microfacetRenderAcc.Add(microfacetRgb.X - merlOutgoing.R);
            microfacetRenderAcc.Add(microfacetRgb.Y - merlOutgoing.G);
            microfacetRenderAcc.Add(microfacetRgb.Z - merlOutgoing.B);
        }

        return new BrdfComparisonRow(
            materialName,
            roughness,
            rgbBaseColorShaderAcc.Rmse,
            ior.HasValue ? brdfAcc.Rmse : double.NaN,
            ior.HasValue ? lowAcc.Rmse : double.NaN,
            ior.HasValue ? iorBaseColorShaderAcc.Rmse : double.NaN,
            ior.HasValue ? microfacetRenderAcc.Rmse : double.NaN
        );
    }

    // Löw et al. weighted log-error: E = sinThetaO * (ln(1 + cosThetaI*f_measured) -
    // ln(1 + cosThetaI*f_model))^2, per color channel. RmseAccumulator squares its residual
    // internally, so feeding it sqrt(sinThetaO) * (ym - ya) reproduces E exactly once
    // squared.
    private static void AddLowResidual(
        ref RmseAccumulator acc,
        double cosThetaI,
        double sinThetaO,
        double measured,
        double model
    )
    {
        // measured/model are meant to be physical (non-negative) reflectance-like
        // quantities; ReflectanceRgb.ToLinearRgb's sRGB-primaries matrix can project an
        // out-of-gamut spectral reflectance to a slightly negative RGB component (a
        // color-space artifact, not a real negative reflectance), which would otherwise
        // take Log of a value <= -1 and poison the whole accumulator with NaN.
        var ym = Math.Log(1.0 + cosThetaI * Math.Max(0.0, measured));
        var ya = Math.Log(1.0 + cosThetaI * Math.Max(0.0, model));
        acc.Add(Math.Sqrt(sinThetaO) * (ym - ya));
    }
}
