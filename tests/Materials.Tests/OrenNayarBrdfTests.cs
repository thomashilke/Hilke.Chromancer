using System;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Materials.Tests;

public class OrenNayarBrdfTests
{
    private static readonly SpectralRange Range = new(400.0, 700.0, 4);

    [Fact]
    public void Evaluate_IsZero_WhenIncidentDirectionIsBelowTheHorizon()
    {
        var brdf = new OrenNayarBrdf(0.5, SpectralDistribution.Constant(Range, 0.8));
        var n = Vector3.UnitY;
        var below = new Vector3(0f, -1f, 0f);

        var result = brdf.Evaluate(below, n, n);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(0.0, result[i]);
    }

    [Fact]
    public void Evaluate_IsZero_WhenViewDirectionIsBelowTheHorizon()
    {
        var brdf = new OrenNayarBrdf(0.5, SpectralDistribution.Constant(Range, 0.8));
        var n = Vector3.UnitY;
        var below = new Vector3(0f, -1f, 0f);

        var result = brdf.Evaluate(n, below, n);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(0.0, result[i]);
    }

    [Fact]
    public void Evaluate_AtZeroRoughness_ReducesToLambertianAlbedoOverPi()
    {
        var albedo = SpectralDistribution.Constant(Range, 0.8);
        var brdf = new OrenNayarBrdf(0.0, albedo);
        var n = Vector3.UnitY;

        var result = brdf.Evaluate(n, n, n);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(albedo[i] / Math.PI, result[i], 9);
    }

    [Fact]
    public void Evaluate_ObeysHelmholtzReciprocity()
    {
        var albedo = SpectralDistribution.Constant(Range, 0.6);
        var brdf = new OrenNayarBrdf(0.5, albedo);
        var n = Vector3.UnitY;
        var wi = Vector3.Normalize(new Vector3(0.3f, 1f, 0.1f));
        var wo = Vector3.Normalize(new Vector3(-0.2f, 1f, 0.4f));

        var forward = brdf.Evaluate(wi, wo, n);
        var reversed = brdf.Evaluate(wo, wi, n);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.Equal(forward[i], reversed[i], 12);
    }

    [Fact]
    public void Constructor_RejectsRoughnessOutsideZeroOne()
    {
        var albedo = SpectralDistribution.Constant(Range, 0.6);

        Assert.Throws<ArgumentOutOfRangeException>(() => new OrenNayarBrdf(-0.1, albedo));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OrenNayarBrdf(1.1, albedo));
    }
}
