using System;
using Hilke.Chromancer.Materials;
using Xunit;

namespace Hilke.Chromancer.Materials.Tests;

public class MicrofacetDistributionTests
{
    [Theory]
    [InlineData(MicrofacetDistributionType.Ggx, 0.04)]
    [InlineData(MicrofacetDistributionType.Ggx, 0.25)]
    [InlineData(MicrofacetDistributionType.Ggx, 0.64)]
    [InlineData(MicrofacetDistributionType.Beckmann, 0.04)]
    [InlineData(MicrofacetDistributionType.Beckmann, 0.25)]
    [InlineData(MicrofacetDistributionType.Beckmann, 0.64)]
    public void D_NormalizedOverHemisphere_IntegratesToOne(
        MicrofacetDistributionType type,
        double alpha
    )
    {
        // Every valid NDF satisfies ∫_hemisphere D(m) * cosThetaM dω = 1 (Walter et al.
        // 2007 eq. 1). D is isotropic in phi, so the integral factorizes to
        // 2π * ∫[0, π/2) D(cosθ) * cosθ * sinθ dθ, evaluated here by midpoint quadrature.
        const int steps = 200_000;
        var dTheta = Math.PI / 2.0 / steps;
        var integral = 0.0;
        for (var i = 0; i < steps; i++)
        {
            var theta = (i + 0.5) * dTheta;
            var cosTheta = Math.Cos(theta);
            var sinTheta = Math.Sin(theta);
            integral +=
                MicrofacetDistribution.D(type, cosTheta, alpha) * cosTheta * sinTheta * dTheta;
        }
        integral *= 2.0 * Math.PI;

        Assert.Equal(1.0, integral, 2);
    }

    [Theory]
    [InlineData(MicrofacetDistributionType.Ggx)]
    [InlineData(MicrofacetDistributionType.Beckmann)]
    public void G1_IsBoundedInZeroOne(MicrofacetDistributionType type)
    {
        const double alpha = 0.3;
        foreach (var cosTheta in new[] { 0.05, 0.2, 0.5, 0.8, 0.99, 1.0 })
        {
            var g1 = MicrofacetDistribution.G1(type, cosTheta, alpha);
            Assert.InRange(g1, 0.0, 1.0);
        }
    }

    [Theory]
    [InlineData(MicrofacetDistributionType.Ggx)]
    [InlineData(MicrofacetDistributionType.Beckmann)]
    public void D_And_G1_VanishAtOrBelowTheHorizon(MicrofacetDistributionType type)
    {
        Assert.Equal(0.0, MicrofacetDistribution.D(type, -0.1, 0.3));
        Assert.Equal(0.0, MicrofacetDistribution.D(type, 0.0, 0.3));
        Assert.Equal(0.0, MicrofacetDistribution.G1(type, -0.1, 0.3));
        Assert.Equal(0.0, MicrofacetDistribution.G1(type, 0.0, 0.3));
    }

    [Theory]
    [InlineData(MicrofacetDistributionType.Ggx)]
    [InlineData(MicrofacetDistributionType.Beckmann)]
    public void G1_AtNormalIncidence_IsUnmasked(MicrofacetDistributionType type)
    {
        // A direction exactly along the macro normal grazes no neighboring facets: G1 = 1.
        Assert.Equal(1.0, MicrofacetDistribution.G1(type, 1.0, 0.3), 9);
    }

    [Theory]
    [InlineData(0.05)]
    [InlineData(0.3)]
    [InlineData(0.7)]
    [InlineData(1.0)]
    public void Ess_AtNearZeroRoughness_IsNearOne(double mu)
    {
        // A near-perfect mirror loses essentially no energy to unmodeled inter-reflection:
        // G1 -> 1 for any fixed mu > 0 as alpha -> 0, so Ess -> 1 (see BuildEssTable's
        // analytic-limit row).
        Assert.Equal(1.0, MicrofacetDistribution.Ess(mu, 0.0001), 2);
    }

    [Theory]
    [InlineData(0.05, 0.0001)]
    [InlineData(0.3, 0.09)]
    [InlineData(0.5, 0.36)]
    [InlineData(0.2, 0.81)]
    [InlineData(0.9, 1.0)]
    public void Ess_IsBoundedInZeroOne(double mu, double alpha)
    {
        Assert.InRange(MicrofacetDistribution.Ess(mu, alpha), 0.0, 1.0 + 1e-9);
    }

    [Theory]
    [InlineData(0.3, 0.09, 0.9454)]
    [InlineData(0.5, 0.36, 0.7764)]
    [InlineData(0.2, 0.81, 0.5959)]
    public void Ess_AtKnownPoints_MatchesAdaptiveQuadratureReference(
        double mu,
        double alpha,
        double expected
    )
    {
        // Reference values from an independent double-precision adaptive quadrature
        // (scipy.integrate.dblquad, epsabs/epsrel = 1e-6) of the same raw hemisphere
        // integral Ess is a GGX-VNDF Monte Carlo estimator for -- cross-checked during
        // development, not re-derived here. Table bilinear interpolation (17 samples/axis)
        // adds a little more slack on top of the estimator's own ~2e-3 agreement.
        Assert.True(
            Math.Abs(expected - MicrofacetDistribution.Ess(mu, alpha)) < 0.01,
            $"Ess(mu={mu}, alpha={alpha})={MicrofacetDistribution.Ess(mu, alpha)} should be within 0.01 of the reference {expected}."
        );
    }

    [Theory]
    [InlineData(0.3)]
    [InlineData(0.6)]
    [InlineData(0.9)]
    public void Ess_AtFixedIncidence_DecreasesAsRoughnessIncreases(double mu)
    {
        // Once past the near-mirror regime, rougher surfaces mask/shadow more of their own
        // reflected light -- the multi-scatter term this feeds only grows with roughness.
        var previous = MicrofacetDistribution.Ess(mu, 0.09); // roughness = 0.3
        foreach (var roughness in new[] { 0.4, 0.6, 0.8, 1.0 })
        {
            var ess = MicrofacetDistribution.Ess(mu, roughness * roughness);
            Assert.True(
                ess <= previous + 1e-9,
                $"Ess(mu={mu}, roughness={roughness})={ess} should not exceed the previous (smoother) roughness's {previous}."
            );
            previous = ess;
        }
    }

    [Fact]
    public void Eavg_AtNearZeroRoughness_IsNearOne()
    {
        Assert.Equal(1.0, MicrofacetDistribution.Eavg(0.0001), 2);
    }

    [Theory]
    [InlineData(0.09)] // roughness = 0.3
    [InlineData(0.36)] // roughness = 0.6
    [InlineData(0.64)] // roughness = 0.8
    public void Eavg_MatchesTrapezoidalIntegralOfEss(double alpha)
    {
        // Self-consistency check: Eavg(alpha) = 2 * integral_0^1 Ess(mu, alpha) * mu dmu,
        // independently re-quadratured here (not reusing BuildEavgTable's own code) against
        // dense samples of the public Ess accessor.
        const int steps = 2000;
        var dMu = 1.0 / steps;
        var sum = 0.0;
        for (var i = 0; i <= steps; i++)
        {
            var mu = i * dMu;
            var weight = i == 0 || i == steps ? 0.5 : 1.0;
            sum += MicrofacetDistribution.Ess(mu, alpha) * mu * weight;
        }
        var expected = 2.0 * sum * dMu;

        Assert.Equal(expected, MicrofacetDistribution.Eavg(alpha), 2);
    }
}
