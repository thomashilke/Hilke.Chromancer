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
}
