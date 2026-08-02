using System;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class PidControllerTests
{
    [Fact]
    public void Update_ProportionalOnly_OutputEqualsGainTimesError()
    {
        var pid = new PidController(proportionalGain: 2.0, integralGain: 0.0, derivativeGain: 0.0);

        pid.Update(error: 3.0, deltaTimeSeconds: 0.5);
        var output = pid.Output;

        Assert.Equal(6.0, output, 12);
    }

    [Fact]
    public void Update_ProportionalOnly_IsNotScaledByDeltaTime()
    {
        var pid = new PidController(proportionalGain: 1.0, integralGain: 0.0, derivativeGain: 0.0);

        pid.Update(error: 5.0, deltaTimeSeconds: 0.001);
        var outputSmallDt = pid.Output;

        pid.Reset();

        pid.Update(error: 5.0, deltaTimeSeconds: 10.0);
        var outputLargeDt = pid.Output;

        Assert.Equal(outputSmallDt, outputLargeDt, 12);
    }

    [Fact]
    public void Update_IntegralOnly_AccumulatesErrorOverTime()
    {
        var pid = new PidController(proportionalGain: 0.0, integralGain: 1.0, derivativeGain: 0.0);

        pid.Update(error: 1.0, deltaTimeSeconds: 1.0);
        var first = pid.Output;
        pid.Update(error: 1.0, deltaTimeSeconds: 1.0);
        var second = pid.Output;

        Assert.Equal(1.0, first, 12);
        Assert.Equal(2.0, second, 12); // integral = 1*1 + 1*1 = 2
    }

    [Fact]
    public void Update_DerivativeOnly_FirstCallIsZeroNoPreviousError()
    {
        var pid = new PidController(proportionalGain: 0.0, integralGain: 0.0, derivativeGain: 1.0);

        pid.Update(error: 5.0, deltaTimeSeconds: 1.0);
        var first = pid.Output;

        Assert.Equal(0.0, first, 12);
    }

    [Fact]
    public void Update_DerivativeOnly_SecondCallIsRateOfChange()
    {
        var pid = new PidController(proportionalGain: 0.0, integralGain: 0.0, derivativeGain: 2.0);

        pid.Update(error: 1.0, deltaTimeSeconds: 1.0);
        pid.Update(error: 4.0, deltaTimeSeconds: 1.0);
        var second = pid.Output;

        Assert.Equal(2.0 * (4.0 - 1.0) / 1.0, second, 12);
    }

    [Fact]
    public void Update_ClampsOutputToBounds()
    {
        var pid = new PidController(
            proportionalGain: 10.0,
            integralGain: 0.0,
            derivativeGain: 0.0,
            outputMin: -1.0,
            outputMax: 1.0
        );

        pid.Update(error: 100.0, deltaTimeSeconds: 1.0);
        Assert.Equal(1.0, pid.Output, 12);

        pid.Update(error: -100.0, deltaTimeSeconds: 1.0);
        Assert.Equal(-1.0, pid.Output, 12);
    }

    [Fact]
    public void Reset_ClearsIntegralAndDerivativeHistory()
    {
        var pid = new PidController(proportionalGain: 0.0, integralGain: 1.0, derivativeGain: 1.0);
        pid.Update(error: 5.0, deltaTimeSeconds: 1.0);
        pid.Update(error: 5.0, deltaTimeSeconds: 1.0);

        pid.Reset();
        pid.Update(error: 1.0, deltaTimeSeconds: 1.0);
        var afterReset = pid.Output;

        // Integral term = 1*1 = 1 (not accumulated from before reset); derivative term = 0
        // (no previous error survives the reset).
        Assert.Equal(1.0, afterReset, 12);
    }

    [Theory]
    [InlineData(-1.0, 0.0, 0.0)]
    [InlineData(0.0, -1.0, 0.0)]
    [InlineData(0.0, 0.0, -1.0)]
    public void Constructor_RejectsNegativeGains(double kp, double ki, double kd)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PidController(kp, ki, kd));
    }

    [Fact]
    public void Constructor_RejectsOutputMaxBelowOutputMin()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PidController(1.0, 0.0, 0.0, outputMin: 1.0, outputMax: -1.0)
        );
    }

    [Fact]
    public void ClosedLoop_DrivesASimpleIntegratorPlantToSetpoint()
    {
        // A genuine closed-loop check, not just per-call formula arithmetic: state is a
        // first-order plant (state += output * dt, the same "controller output accumulates
        // into the controlled quantity" pattern AutoExposure uses on log2(exposure)).
        // Confirms the controller actually converges a real plant to its setpoint rather
        // than just producing plausible-looking numbers in isolation.
        const double setpoint = 10.0;
        var pid = new PidController(proportionalGain: 0.8, integralGain: 0.3, derivativeGain: 0.05);
        var state = 0.0;
        const double dt = 1.0 / 60.0;

        for (var step = 0; step < 600; step++)
        {
            var error = setpoint - state;
            pid.Update(error, dt);
            var output = pid.Output;
            state += output * dt;
        }

        var relativeError = Math.Abs(state - setpoint) / setpoint;
        Assert.True(relativeError < 0.01, $"state={state}, setpoint={setpoint}");
    }
}
