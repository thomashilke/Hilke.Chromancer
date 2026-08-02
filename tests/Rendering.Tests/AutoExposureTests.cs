using System;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class AutoExposureTests
{
    private static PidController DefaultPid() =>
        new(
            proportionalGain: 0.6,
            integralGain: 0.1,
            derivativeGain: 0.0,
            outputMin: -0.5,
            outputMax: 0.5
        );

    [Fact]
    public void Constructor_RejectsNonPositiveTargetLuminance()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AutoExposure(DefaultPid(), targetLuminance: 0.0)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new AutoExposure(DefaultPid(), targetLuminance: -1.0)
        );
    }

    [Fact]
    public void Constructor_RejectsNullController()
    {
        Assert.Throws<ArgumentNullException>(() => new AutoExposure(null!, 0.18));
    }

    [Fact]
    public void NextExposure_AlreadyAtTarget_LeavesExposureUnchanged()
    {
        // Zero-gain controller: any error maps to output 0, so the exposure correction
        // factor 2^0 = 1 exactly regardless of measurement -- isolates "does NextExposure
        // apply the PID's output correctly" from "does the PID itself converge".
        var autoExposure = new AutoExposure(
            new PidController(0.0, 0.0, 0.0),
            targetLuminance: 0.18
        );

        autoExposure.Update(
            currentExposure: 2.0,
            currentSensorExposureGain: 2.0,
            measuredSceneLuminance: 0.5,
            deltaTimeSeconds: 1.0 / 60.0
        );

        var next = autoExposure.Exposure;

        Assert.Equal(2.0, next, 12);
    }

    [Fact]
    public void NextExposure_SceneDarkerThanTarget_IncreasesExposure()
    {
        var autoExposure = new AutoExposure(DefaultPid(), targetLuminance: 0.18);

        autoExposure.Update(
            currentExposure: 1.0,
            currentSensorExposureGain: 1.0,
            measuredSceneLuminance: 0.01, // much darker than target
            deltaTimeSeconds: 1.0 / 60.0
        );

        var next = autoExposure.Exposure;

        Assert.True(next > 1.0, $"expected exposure to increase for a dark scene, got {next}");
    }

    [Fact]
    public void NextExposure_SceneBrighterThanTarget_DecreasesExposure()
    {
        var autoExposure = new AutoExposure(DefaultPid(), targetLuminance: 0.18);

        autoExposure.Update(
            currentExposure: 1.0,
            currentSensorExposureGain: 1.0,
            measuredSceneLuminance: 5.0, // much brighter than target
            deltaTimeSeconds: 1.0 / 60.0
        );

        var next = autoExposure.Exposure;

        Assert.True(next < 1.0, $"expected exposure to decrease for a bright scene, got {next}");
    }

    [Theory]
    [InlineData(0.001)] // very dark scene
    [InlineData(1000.0)] // very bright scene
    public void NextExposure_RepeatedCalls_ConvergeExposedLuminanceToTarget(
        double measuredSceneLuminance
    )
    {
        const double target = 0.18;
        var autoExposure = new AutoExposure(DefaultPid(), targetLuminance: target);
        var exposure = 1.0;
        const double dt = 1.0 / 60.0;

        for (var frame = 0; frame < 600; frame++)
        {
            autoExposure.Update(exposure, exposure, measuredSceneLuminance, dt);
            exposure = autoExposure.Exposure;
        }

        var exposedLuminance = exposure * measuredSceneLuminance;
        var relativeError = Math.Abs(exposedLuminance - target) / target;
        Assert.True(
            relativeError < 0.1,
            $"exposedLuminance={exposedLuminance}, target={target}, relativeError={relativeError}"
        );
    }

    [Fact]
    public void NextExposure_NeverReturnsNegative()
    {
        var autoExposure = new AutoExposure(
            new PidController(10.0, 0.0, 0.0, outputMin: -1000.0, outputMax: 1000.0),
            targetLuminance: 0.18
        );

        autoExposure.Update(
            currentExposure: 1.0,
            currentSensorExposureGain: 1.0,
            measuredSceneLuminance: 1e9, // absurdly bright, should drive a huge negative correction
            deltaTimeSeconds: 1.0
        );

        var next = autoExposure.Exposure;

        Assert.True(next >= 0.0, $"exposure must never go negative, got {next}");
    }
}
