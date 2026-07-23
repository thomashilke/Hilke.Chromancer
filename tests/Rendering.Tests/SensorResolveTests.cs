using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class SensorResolveTests
{
    [Fact]
    public void Luminance_WhiteRgb_IsOne()
    {
        Assert.Equal(1.0, SensorResolve.Luminance(Vector3.One), 6);
    }

    [Fact]
    public void Luminance_Zero_IsZero()
    {
        Assert.Equal(0.0, SensorResolve.Luminance(Vector3.Zero), 9);
    }

    [Fact]
    public void ApplyChannelShotNoise_ZeroAmount_IsNoOp()
    {
        var result = SensorResolve.ApplyChannelShotNoise(
            2.0f,
            amount: 0.0,
            standardNormalSample: 5.0
        );

        Assert.Equal(2.0f, result, 6);
    }

    [Fact]
    public void ApplyChannelShotNoise_ZeroChannel_IsNoOp()
    {
        var result = SensorResolve.ApplyChannelShotNoise(
            0.0f,
            amount: 0.5,
            standardNormalSample: 3.0
        );

        Assert.Equal(0.0f, result, 6);
    }

    [Fact]
    public void ApplyChannelShotNoise_PositiveSample_IncreasesBySigmaTimesSample()
    {
        // sigma = amount * sqrt(channel); a +1 standard-normal draw must land exactly one
        // sigma above the noiseless value -- same additive-Gaussian shot-noise model as
        // SpectralResolve.ApplySensorNoise, applied per channel instead of to luminance.
        const float channel = 4.0f;
        const double amount = 0.1;
        var sigma = amount * Math.Sqrt(channel);

        var result = SensorResolve.ApplyChannelShotNoise(
            channel,
            amount,
            standardNormalSample: 1.0
        );

        Assert.Equal(channel + sigma, result, 6);
    }

    [Fact]
    public void ApplyChannelShotNoise_LargeNegativeSample_ClampsToZero()
    {
        var result = SensorResolve.ApplyChannelShotNoise(
            1.0f,
            amount: 0.5,
            standardNormalSample: -100.0
        );

        Assert.Equal(0.0f, result, 9);
    }

    [Fact]
    public void ApplyExposureAndToneMap_ZeroSensorNoise_MatchesNoiselessFormula()
    {
        var linearRgb = new Vector3(2.0f, 2.0f, 2.0f);
        const double exposure = 1.5;

        var result = SensorResolve.ApplyExposureAndToneMap(
            linearRgb,
            exposure,
            ToneMapOperator.Reinhard,
            sensorNoiseAmount: 0.0,
            standardNormalSamples: Vector3.Zero
        );

        var exposed = linearRgb * (float)exposure;
        var luminance = SensorResolve.Luminance(exposed);
        var mapped = ToneMapping.Apply(luminance, ToneMapOperator.Reinhard);
        var expected = exposed * (float)(mapped / luminance);

        Assert.Equal(expected.X, result.X, 6);
        Assert.Equal(expected.Y, result.Y, 6);
        Assert.Equal(expected.Z, result.Z, 6);
    }

    [Fact]
    public void ApplyExposureAndToneMap_ZeroLinearRgb_IsZero()
    {
        var result = SensorResolve.ApplyExposureAndToneMap(
            Vector3.Zero,
            exposure: 1.0,
            ToneMapOperator.Reinhard,
            sensorNoiseAmount: 0.0,
            standardNormalSamples: Vector3.Zero
        );

        Assert.Equal(Vector3.Zero, result);
    }

    [Fact]
    public void ApplyExposureAndToneMap_ReinhardMidLuminance_MatchesClosedForm()
    {
        // Unit-luminance white input -> Reinhard L/(1+L) = 0.5, matching
        // SpectralResolveTests.Resolve_D65WhiteAtUnitExposure_MatchesReinhardClosedForm's
        // same reference point.
        var white = new Vector3(1.0f, 1.0f, 1.0f);

        var result = SensorResolve.Resolve(
            white,
            exposure: 1.0,
            ToneMapOperator.Reinhard,
            sensorNoiseAmount: 0.0,
            standardNormalSamples: Vector3.Zero
        );

        Assert.Equal(0.7354, result.X, 3);
        Assert.Equal(0.7354, result.Y, 3);
        Assert.Equal(0.7354, result.Z, 3);
    }

    [Fact]
    public void Resolve_UsesSelectedToneMapper_ReinhardVsAcesDiffer()
    {
        var linearRgb = new Vector3(3.0f, 3.0f, 3.0f);

        var reinhard = SensorResolve.Resolve(
            linearRgb,
            exposure: 1.0,
            ToneMapOperator.Reinhard,
            sensorNoiseAmount: 0.0,
            standardNormalSamples: Vector3.Zero
        );
        var aces = SensorResolve.Resolve(
            linearRgb,
            exposure: 1.0,
            ToneMapOperator.Aces,
            sensorNoiseAmount: 0.0,
            standardNormalSamples: Vector3.Zero
        );

        Assert.NotEqual(reinhard, aces);
    }
}
