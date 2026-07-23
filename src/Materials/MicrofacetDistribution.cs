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

    /// <summary>
    /// Number of samples along each axis of the GGX multi-scatter energy-compensation
    /// table (<see cref="Ess"/>/<see cref="Eavg"/>) — both axes span [0, 1] uniformly:
    /// roughness (not alpha — <see cref="Ess"/> converts internally) for one axis,
    /// cosThetaV for the other. Public so <c>Rendering.MetallicRoughnessMaterial</c> can
    /// size the matching GLSL array it uploads this table into.
    /// </summary>
    public const int GgxEssTableSamples = 17;

    /// <summary>Monte Carlo sample count per table cell — see <see cref="BuildEssTable"/>.</summary>
    private const int EssTableMonteCarloSamples = 2048;

    // Row-major: _ggxEssTable[roughnessIndex * GgxEssTableSamples + muIndex].
    private static readonly double[] _ggxEssTable = BuildEssTable();
    private static readonly double[] _ggxEavgTable = BuildEavgTable(_ggxEssTable);

    /// <summary>
    /// <see cref="_ggxEssTable"/>/<see cref="_ggxEavgTable"/> converted once to
    /// <c>float</c>, exposed only so <c>Rendering.MetallicRoughnessMaterial</c> can upload
    /// them as uniforms for <c>assets/shaders/metallic_roughness.glsl</c>'s mirrored GLSL
    /// lookup — do not use these for C# lookups, call <see cref="Ess"/>/<see cref="Eavg"/>
    /// instead.
    /// </summary>
    public static readonly float[] GgxEssTableF32 = Array.ConvertAll(_ggxEssTable, v => (float)v);

    /// <inheritdoc cref="GgxEssTableF32"/>
    public static readonly float[] GgxEavgTableF32 = Array.ConvertAll(_ggxEavgTable, v => (float)v);

    /// <summary>
    /// GGX single-scattering "white furnace" directional-hemispherical albedo: how much of
    /// the light a perfectly reflective (Fresnel forced to 1 everywhere) GGX-distributed
    /// microfacet surface still reflects after exactly one bounce, for a ray arriving at
    /// <paramref name="cosThetaV"/> against a surface of the given <paramref name="alpha"/>
    /// (roughness-squared). Strictly below 1 wherever the single-scattering model loses
    /// energy to unmodeled inter-reflection between facets — see Kulla &amp; Conty,
    /// "Revisiting Physically Based Shading at Imageworks" (SIGGRAPH 2017 course notes) and
    /// Turquin, "Practical multiple scattering compensation for microfacet models" (2019).
    /// <see cref="Materials.MicrofacetBrdf"/> and
    /// <see cref="Hilke.Chromancer.Rendering.SpectralMetallicRoughnessShading"/> both can
    /// optionally add a compensating "multi-scatter" lobe sized by <c>(1 - Ess)</c> to
    /// recover it, when their respective multi-scatter-compensation toggle is enabled —
    /// GGX only; Beckmann's single-scatter form has no equivalent table. Bilinearly
    /// interpolated from a table precomputed once per process (not per call) via GGX-VNDF
    /// importance sampling — see <see cref="DirectionalAlbedoGgx"/>.
    /// </summary>
    public static double Ess(double cosThetaV, double alpha)
    {
        var roughness = Math.Clamp(Math.Sqrt(alpha), 0.0, 1.0);
        var mu = Math.Clamp(cosThetaV, 0.0, 1.0);
        return BilinearSample(_ggxEssTable, roughness, mu);
    }

    /// <summary>
    /// Cosine-weighted hemispherical average of <see cref="Ess"/>:
    /// $E_{avg}(\alpha) = 2\int_0^1 E_{ss}(\mu,\alpha)\,\mu\,d\mu$ — the normalization the
    /// multi-scatter compensation term divides by (see <see cref="Ess"/>'s remarks).
    /// </summary>
    public static double Eavg(double alpha)
    {
        var roughness = Math.Clamp(Math.Sqrt(alpha), 0.0, 1.0);
        return LinearSample(_ggxEavgTable, roughness);
    }

    private static double BilinearSample(double[] table, double roughness, double mu)
    {
        var r = roughness * (GgxEssTableSamples - 1);
        var m = mu * (GgxEssTableSamples - 1);
        var r0 = Math.Clamp((int)Math.Floor(r), 0, GgxEssTableSamples - 2);
        var m0 = Math.Clamp((int)Math.Floor(m), 0, GgxEssTableSamples - 2);
        var tr = Math.Clamp(r - r0, 0.0, 1.0);
        var tm = Math.Clamp(m - m0, 0.0, 1.0);

        var v00 = table[r0 * GgxEssTableSamples + m0];
        var v01 = table[r0 * GgxEssTableSamples + m0 + 1];
        var v10 = table[(r0 + 1) * GgxEssTableSamples + m0];
        var v11 = table[(r0 + 1) * GgxEssTableSamples + m0 + 1];

        var v0 = v00 + (v01 - v00) * tm;
        var v1 = v10 + (v11 - v10) * tm;
        return v0 + (v1 - v0) * tr;
    }

    private static double LinearSample(double[] table, double roughness)
    {
        var r = roughness * (GgxEssTableSamples - 1);
        var r0 = Math.Clamp((int)Math.Floor(r), 0, GgxEssTableSamples - 2);
        var t = Math.Clamp(r - r0, 0.0, 1.0);
        return table[r0] + (table[r0 + 1] - table[r0]) * t;
    }

    private static double[] BuildEssTable()
    {
        var table = new double[GgxEssTableSamples * GgxEssTableSamples];
        for (var ri = 0; ri < GgxEssTableSamples; ri++)
        {
            var roughness = (double)ri / (GgxEssTableSamples - 1);
            // roughness = 0 (perfect mirror): G1 -> 1 for every fixed mu > 0 as alpha -> 0,
            // so Ess -> 1 exactly (no masking loss); skip the (numerically singular at
            // alpha = 0) quadrature and assign the analytic limit directly.
            for (var mi = 0; mi < GgxEssTableSamples; mi++)
            {
                var mu = (double)mi / (GgxEssTableSamples - 1);
                table[(ri * GgxEssTableSamples) + mi] =
                    ri == 0 ? 1.0 : DirectionalAlbedoGgx(mu, roughness * roughness);
            }
        }
        return table;
    }

    private static double[] BuildEavgTable(double[] essTable)
    {
        var table = new double[GgxEssTableSamples];
        var dMu = 1.0 / (GgxEssTableSamples - 1);
        for (var ri = 0; ri < GgxEssTableSamples; ri++)
        {
            var sum = 0.0;
            for (var mi = 0; mi < GgxEssTableSamples; mi++)
            {
                var mu = (double)mi / (GgxEssTableSamples - 1);
                var weight = mi == 0 || mi == GgxEssTableSamples - 1 ? 0.5 : 1.0; // trapezoidal
                sum += essTable[(ri * GgxEssTableSamples) + mi] * mu * weight;
            }
            table[ri] = 2.0 * sum * dMu;
        }
        return table;
    }

    /// <summary>
    /// Monte Carlo estimate of the single-scatter GGX directional albedo at incidence
    /// <paramref name="mu"/> = cos(theta_i), Fresnel forced to 1 (the "white furnace" test
    /// — see <see cref="Ess"/>). Uses GGX-VNDF importance sampling (Heitz, "Sampling the
    /// GGX Distribution of Visible Normals," JCGT 2018) driven by a deterministic
    /// Hammersley low-discrepancy sequence: with VNDF sampling, the D(m), G1(wi), and
    /// Jacobian terms all cancel the sampling PDF exactly, collapsing the whole hemisphere
    /// integral to a plain average of G1(cosThetaO, alpha) over the sampled outgoing
    /// directions — this is what makes the estimator converge (validated against adaptive
    /// quadrature to within ~2e-3 during development) fast enough to run in a static
    /// initializer instead of needing precomputed/committed table data.
    /// </summary>
    private static double DirectionalAlbedoGgx(double mu, double alpha)
    {
        var sinThetaI = Math.Sqrt(Math.Max(0.0, 1.0 - mu * mu));
        double wiX = sinThetaI,
            wiZ = mu;

        var sum = 0.0;
        for (var k = 0; k < EssTableMonteCarloSamples; k++)
        {
            var u1 = (double)k / EssTableMonteCarloSamples;
            var u2 = RadicalInverseVdc((uint)k);
            SampleGgxVndf(wiX, 0.0, wiZ, alpha, u1, u2, out var neX, out var neY, out var neZ);

            // wo = reflect(-wi, Ne) = 2 * dot(wi, Ne) * Ne - wi; only cosThetaO = wo.Z matters.
            var dotWiNe = (wiX * neX) + (wiZ * neZ);
            var woZ = (2.0 * dotWiNe * neZ) - wiZ;
            if (woZ > 0.0)
                sum += G1(MicrofacetDistributionType.Ggx, woZ, alpha);
        }
        return sum / EssTableMonteCarloSamples;
    }

    /// <summary>Van der Corput radical inverse, base 2 (bit-reversal) — paired with a
    /// linear index sequence to form the 2D Hammersley low-discrepancy point set <see
    /// cref="DirectionalAlbedoGgx"/> samples with.</summary>
    private static double RadicalInverseVdc(uint bits)
    {
        bits = (bits << 16) | (bits >> 16);
        bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
        bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
        bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
        bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
        return bits * 2.3283064365386963e-10; // bits / 2^32
    }

    /// <summary>
    /// GGX-VNDF importance sampling (Heitz 2018), isotropic case ($\alpha_x = \alpha_y =$
    /// <paramref name="alpha"/>). <paramref name="wiX"/>/<paramref name="wiY"/>/<paramref
    /// name="wiZ"/> is the direction visible normals are sampled with respect to, in a
    /// local frame where Z is the macro-surface normal; the sampled microfacet normal (same
    /// frame) is written to <paramref name="neX"/>/<paramref name="neY"/>/<paramref
    /// name="neZ"/>.
    /// </summary>
    private static void SampleGgxVndf(
        double wiX,
        double wiY,
        double wiZ,
        double alpha,
        double u1,
        double u2,
        out double neX,
        out double neY,
        out double neZ
    )
    {
        // Section 3.2: transform the view direction into the hemisphere configuration.
        double vhX = alpha * wiX,
            vhY = alpha * wiY,
            vhZ = wiZ;
        var vhLen = Math.Sqrt((vhX * vhX) + (vhY * vhY) + (vhZ * vhZ));
        vhX /= vhLen;
        vhY /= vhLen;
        vhZ /= vhLen;

        // Section 4.1: orthonormal basis (avoiding a degenerate cross product at the pole).
        var lenSq = (vhX * vhX) + (vhY * vhY);
        double t1X,
            t1Y;
        if (lenSq > 0.0)
        {
            var invLen = 1.0 / Math.Sqrt(lenSq);
            t1X = -vhY * invLen;
            t1Y = vhX * invLen;
        }
        else
        {
            t1X = 1.0;
            t1Y = 0.0;
        }
        var t2X = -vhZ * t1Y;
        var t2Y = vhZ * t1X;
        var t2Z = (vhX * t1Y) - (vhY * t1X);

        // Section 4.2: parameterization of the projected area.
        var r = Math.Sqrt(u1);
        var phi = 2.0 * Math.PI * u2;
        var p1 = r * Math.Cos(phi);
        var p2Raw = r * Math.Sin(phi);
        var s = 0.5 * (1.0 + vhZ);
        var p2 = ((1.0 - s) * Math.Sqrt(Math.Max(0.0, 1.0 - (p1 * p1)))) + (s * p2Raw);

        // Section 4.3: reprojection onto hemisphere.
        var nhScale = Math.Sqrt(Math.Max(0.0, 1.0 - (p1 * p1) - (p2 * p2)));
        var nhX = (p1 * t1X) + (p2 * t2X) + (nhScale * vhX);
        var nhY = (p1 * t1Y) + (p2 * t2Y) + (nhScale * vhY);
        var nhZ = (p2 * t2Z) + (nhScale * vhZ);

        // Section 3.4: transform back to the ellipsoid configuration.
        neX = alpha * nhX;
        neY = alpha * nhY;
        neZ = Math.Max(0.0, nhZ);
        var neLen = Math.Sqrt((neX * neX) + (neY * neY) + (neZ * neZ));
        neX /= neLen;
        neY /= neLen;
        neZ /= neLen;
    }
}
