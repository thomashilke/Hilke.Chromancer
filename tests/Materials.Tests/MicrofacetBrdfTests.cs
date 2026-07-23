using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Materials.Tests;

public class MicrofacetBrdfTests
{
    private static readonly SpectralRange Range = new(400.0, 700.0, 4);

    [Fact]
    public void Evaluate_IsZero_WhenIncidentDirectionIsBelowTheHorizon()
    {
        var brdf = new MicrofacetBrdf(
            MicrofacetDistributionType.Ggx,
            0.3,
            ComplexIor.Dielectric(Range, 1.5)
        );
        var n = Vector3.UnitY;
        var below = new Vector3(0f, -1f, 0f);

        var result = brdf.Evaluate(below, n, n);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(0.0, result[i]);
    }

    [Fact]
    public void Evaluate_IsZero_WhenViewDirectionIsBelowTheHorizon()
    {
        var brdf = new MicrofacetBrdf(
            MicrofacetDistributionType.Ggx,
            0.3,
            ComplexIor.Dielectric(Range, 1.5)
        );
        var n = Vector3.UnitY;
        var below = new Vector3(0f, -1f, 0f);

        var result = brdf.Evaluate(n, below, n);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(0.0, result[i]);
    }

    [Theory]
    [InlineData(MicrofacetDistributionType.Ggx)]
    [InlineData(MicrofacetDistributionType.Beckmann)]
    public void Evaluate_AtNormalIncidenceRetroreflection_MatchesManualDGFComposition_ForGold(
        MicrofacetDistributionType distribution
    )
    {
        // wi = wo = n puts the half-vector exactly on the macro normal (cosThetaM = 1) and
        // both cosThetaI/cosThetaO at 1 — evaluate the model's own D/G building blocks plus
        // the Fresnel term it's documented to use (Fresnel.Spectral against the real
        // measured gold IOR) independently, and confirm Evaluate wires them together as
        // D * G * F / (4 * cosThetaI * cosThetaO) with no bugs in the composition.
        const double roughness = 0.3;
        var ior = MeasuredIorPresets.Gold(Range);
        var brdf = new MicrofacetBrdf(distribution, roughness, ior);
        var n = Vector3.UnitY;

        var result = brdf.Evaluate(n, n, n);

        var alpha = roughness * roughness;
        var d = MicrofacetDistribution.D(distribution, 1.0, alpha);
        var g = MicrofacetDistribution.G(distribution, 1.0, 1.0, alpha);
        var fresnel = Fresnel.Spectral(1.0, ior, 1.0);
        var expected = fresnel * (d * g / 4.0);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(expected[i], result[i], 9);
    }

    [Fact]
    public void Evaluate_AtNormalIncidence_DielectricPreset_ReproducesKnownFresnelR0()
    {
        // Same composition check as above, but for a lossless dielectric (n = 1.5, k = 0):
        // R0 = ((n2-n1)/(n2+n1))^2 = 0.04, the same closed-form value FresnelTests already
        // pins down for Fresnel.Dielectric directly.
        const double roughness = 0.5;
        var ior = ComplexIor.Dielectric(Range, 1.5);
        var brdf = new MicrofacetBrdf(MicrofacetDistributionType.Ggx, roughness, ior);
        var n = Vector3.UnitY;

        var result = brdf.Evaluate(n, n, n);

        var alpha = roughness * roughness;
        var d = MicrofacetDistribution.D(MicrofacetDistributionType.Ggx, 1.0, alpha);
        var g = MicrofacetDistribution.G(MicrofacetDistributionType.Ggx, 1.0, 1.0, alpha);
        var expectedGeometry = d * g / 4.0;

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(0.04 * expectedGeometry, result[i], 9);
    }

    [Fact]
    public void Constructor_RejectsRoughnessOutsideZeroOne()
    {
        var ior = ComplexIor.Dielectric(Range, 1.5);

        Assert.Throws<System.ArgumentOutOfRangeException>(() =>
            new MicrofacetBrdf(MicrofacetDistributionType.Ggx, -0.1, ior)
        );
        Assert.Throws<System.ArgumentOutOfRangeException>(() =>
            new MicrofacetBrdf(MicrofacetDistributionType.Ggx, 1.1, ior)
        );
    }

    [Fact]
    public void MultiScatterCompensation_DefaultsToFalse()
    {
        var brdf = new MicrofacetBrdf(
            MicrofacetDistributionType.Ggx,
            0.3,
            ComplexIor.Dielectric(Range, 1.5)
        );

        Assert.False(brdf.MultiScatterCompensation);
    }

    [Fact]
    public void MultiScatterCompensation_WhenEnabled_StrictlyIncreasesReflectance_ForGgx()
    {
        // The Kulla & Conty compensation lobe is strictly additive (it recovers energy the
        // single-scatter term loses, never removes any) -- enabling it must never make
        // Evaluate return less than the disabled (default) result, and at a roughness
        // where the single-scatter model measurably loses energy it must return more.
        const double roughness = 0.6;
        var ior = MeasuredIorPresets.Gold(Range);
        var withoutCompensation = new MicrofacetBrdf(
            MicrofacetDistributionType.Ggx,
            roughness,
            ior
        );
        var withCompensation = new MicrofacetBrdf(
            MicrofacetDistributionType.Ggx,
            roughness,
            ior,
            multiScatterCompensation: true
        );
        var n = Vector3.UnitY;

        var without = withoutCompensation.Evaluate(n, n, n);
        var with = withCompensation.Evaluate(n, n, n);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.True(
                with[i] > without[i],
                $"band {i}: compensated reflectance {with[i]} should exceed uncompensated {without[i]}."
            );
    }

    [Fact]
    public void MultiScatterCompensation_ExactlyMatchesKullaContyFormula_ForGgx()
    {
        // wi = wo = n puts the half-vector exactly on the macro normal (cosThetaM = 1) and
        // both cosThetaI/cosThetaO at 1 -- independently recompute the compensation term
        // (Ess/Eavg via the public accessors, Favg via the same hemispherical quadrature
        // BuildHemisphericalAverageFresnel's doc comment documents) and confirm Evaluate's
        // enabled result equals the disabled result plus exactly that term.
        const double roughness = 0.6;
        var ior = MeasuredIorPresets.Gold(Range);
        var alpha = roughness * roughness;
        var withoutCompensation = new MicrofacetBrdf(
            MicrofacetDistributionType.Ggx,
            roughness,
            ior
        );
        var withCompensation = new MicrofacetBrdf(
            MicrofacetDistributionType.Ggx,
            roughness,
            ior,
            multiScatterCompensation: true
        );
        var n = Vector3.UnitY;

        var without = withoutCompensation.Evaluate(n, n, n);
        var with = withCompensation.Evaluate(n, n, n);

        var ess = MicrofacetDistribution.Ess(1.0, alpha);
        var eavg = MicrofacetDistribution.Eavg(alpha);
        var multiScatterShape = (1.0 - ess) * (1.0 - ess) / (System.Math.PI * (1.0 - eavg));

        const int quadratureSamples = 33;
        for (var band = 0; band < Range.SampleCount; band++)
        {
            var sum = 0.0;
            for (var i = 0; i < quadratureSamples; i++)
            {
                var mu = (double)i / (quadratureSamples - 1);
                var weight = i == 0 || i == quadratureSamples - 1 ? 0.5 : 1.0;
                sum += Fresnel.Reflectance(1.0, ior[band], mu) * mu * weight;
            }
            var favg = 2.0 * sum / (quadratureSamples - 1);
            var fms = favg * favg * eavg / (1.0 - (favg * (1.0 - eavg)));
            var expected = without[band] + (fms * multiScatterShape);

            Assert.Equal(expected, with[band], 9);
        }
    }

    [Fact]
    public void MultiScatterCompensation_IsForcedFalse_ForBeckmann_RegardlessOfConstructorArgument()
    {
        // No Beckmann compensation table exists (see MicrofacetDistribution.Ess's remarks)
        // -- the constructor argument is silently ignored for Beckmann rather than
        // producing an inconsistent "enabled but does nothing" state.
        var brdf = new MicrofacetBrdf(
            MicrofacetDistributionType.Beckmann,
            0.6,
            MeasuredIorPresets.Gold(Range),
            multiScatterCompensation: true
        );

        Assert.False(brdf.MultiScatterCompensation);
    }
}
