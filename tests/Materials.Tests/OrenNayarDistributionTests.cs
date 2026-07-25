using System;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Xunit;

namespace Hilke.Chromancer.Materials.Tests;

public class OrenNayarDistributionTests
{
    [Fact]
    public void GeometricFactor_AtZeroRoughness_EqualsOneExactly()
    {
        var n = Vector3.UnitY;
        var wi = Vector3.Normalize(new Vector3(0.3f, 1f, 0.1f));
        var wo = Vector3.Normalize(new Vector3(-0.2f, 1f, 0.4f));
        var cosThetaI = Vector3.Dot(wi, n);
        var cosThetaO = Vector3.Dot(wo, n);

        var result = OrenNayarDistribution.GeometricFactor(wi, wo, n, cosThetaI, cosThetaO, 0.0);

        Assert.Equal(1.0, result);
    }

    [Fact]
    public void GeometricFactor_IsSymmetric_UnderReciprocity()
    {
        var n = Vector3.UnitY;
        var wi = Vector3.Normalize(new Vector3(0.3f, 1f, 0.1f));
        var wo = Vector3.Normalize(new Vector3(-0.2f, 1f, 0.4f));
        var cosThetaI = Vector3.Dot(wi, n);
        var cosThetaO = Vector3.Dot(wo, n);
        const double roughness = 0.5;

        var forward = OrenNayarDistribution.GeometricFactor(
            wi,
            wo,
            n,
            cosThetaI,
            cosThetaO,
            roughness
        );
        var reversed = OrenNayarDistribution.GeometricFactor(
            wo,
            wi,
            n,
            cosThetaO,
            cosThetaI,
            roughness
        );

        Assert.Equal(forward, reversed, 12);
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    public void GeometricFactor_AtNormalIncidenceRetroreflection_EqualsAExactly(double roughness)
    {
        // wi = wo = n makes cosThetaI = cosThetaO = 1, so sinAlpha = 0 and the whole B term
        // (which multiplies sinAlpha) vanishes regardless of the (degenerate) azimuth term
        // -- only the A coefficient survives.
        var n = Vector3.UnitY;

        var result = OrenNayarDistribution.GeometricFactor(n, n, n, 1.0, 1.0, roughness);

        var sigma = roughness * (Math.PI / 2.0);
        var sigma2 = sigma * sigma;
        var expectedA = 1.0 - (0.5 * sigma2 / (sigma2 + 0.33));

        Assert.Equal(expectedA, result, 9);
    }

    [Fact]
    public void GeometricFactor_GrazingSameAzimuth_IncreasesWithRoughness()
    {
        // Both directions near-grazing, sharing the same azimuth in the tangent plane
        // (cosPhiDiff == 1 exactly) -- the textbook Oren-Nayar retroreflective-brightening
        // configuration: the geometric factor must strictly exceed the flat-Lambertian
        // baseline (1.0, the roughness = 0 value) as roughness increases.
        const float thetaDeg = 80f;
        var thetaRad = thetaDeg * MathF.PI / 180f;
        var n = Vector3.UnitY;
        var wi = new Vector3(MathF.Sin(thetaRad), MathF.Cos(thetaRad), 0f);
        var wo = wi;
        var cosThetaI = Vector3.Dot(wi, n);
        var cosThetaO = Vector3.Dot(wo, n);

        var flat = OrenNayarDistribution.GeometricFactor(wi, wo, n, cosThetaI, cosThetaO, 0.0);
        var rough = OrenNayarDistribution.GeometricFactor(wi, wo, n, cosThetaI, cosThetaO, 0.7);

        Assert.Equal(1.0, flat, 9);
        Assert.True(
            rough > flat,
            $"rough factor {rough} should exceed the flat-Lambertian baseline {flat}."
        );
    }
}
