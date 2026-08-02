using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// A standard textbook discrete-time PID (proportional-integral-derivative) controller:
/// $u(t) = K_p e(t) + K_i \int e \, dt + K_d \frac{de}{dt}$. General-purpose and unaware of
/// what it is controlling — <see cref="AutoExposure"/> is the sole current caller, using it
/// to drive <c>ThinLensCamera.Exposure</c> toward a target metered luminance, but nothing
/// here is exposure-specific, so it is independently testable against textbook PID behavior
/// (see <c>PidControllerTests</c>).
///
/// The proportional term is deliberately NOT scaled by <c>deltaTimeSeconds</c> (an
/// instantaneous, algebraic response to the current error, per the standard formula); the
/// integral term accumulates <c>error * deltaTimeSeconds</c> (rectangular/Euler
/// integration); the derivative term is a first-difference approximation,
/// <c>(error - previousError) / deltaTimeSeconds</c>. The combined output is clamped to
/// <see cref="OutputMin"/>/<see cref="OutputMax"/> — the caller decides what those bounds
/// mean (e.g. a maximum exposure-correction rate).
/// </summary>
public sealed class PidController
{
    public double ProportionalGain { get; }
    public double IntegralGain { get; }
    public double DerivativeGain { get; }
    public double OutputMin { get; }
    public double OutputMax { get; }
    public double Output { get; private set; }

    private double _integral;
    private double _previousError;
    private bool _hasPreviousError;

    public PidController(
        double proportionalGain,
        double integralGain,
        double derivativeGain,
        double outputMin = double.NegativeInfinity,
        double outputMax = double.PositiveInfinity
    )
    {
        if (proportionalGain < 0.0)
            throw new ArgumentOutOfRangeException(
                nameof(proportionalGain),
                "proportionalGain must be >= 0."
            );
        if (integralGain < 0.0)
            throw new ArgumentOutOfRangeException(
                nameof(integralGain),
                "integralGain must be >= 0."
            );
        if (derivativeGain < 0.0)
            throw new ArgumentOutOfRangeException(
                nameof(derivativeGain),
                "derivativeGain must be >= 0."
            );
        if (!(outputMax >= outputMin))
            throw new ArgumentOutOfRangeException(
                nameof(outputMax),
                "outputMax must be >= outputMin."
            );

        ProportionalGain = proportionalGain;
        IntegralGain = integralGain;
        DerivativeGain = derivativeGain;
        OutputMin = outputMin;
        OutputMax = outputMax;
        Output = OutputMin;
    }

    /// <summary>Advances the controller by <paramref name="deltaTimeSeconds"/> given the
    /// latest <paramref name="error"/> (setpoint minus measurement, in whatever unit the
    /// caller is controlling), returning the clamped control output. <paramref name="deltaTimeSeconds"/>
    /// is clamped to a small positive epsilon rather than rejected outright — a render loop
    /// can plausibly report a zero or negative first-frame delta, and a controller that
    /// throws on that would crash the frame loop rather than just skipping a step.
    ///
    /// Anti-windup: whenever <see cref="IntegralGain"/> is positive, the accumulated
    /// integral is clamped so <c>IntegralGain * integral</c> alone can never exceed
    /// <see cref="OutputMin"/>/<see cref="OutputMax"/>. Without this, a large sustained
    /// error (the common case here — an initial exposure many stops from target) keeps
    /// accumulating integral far past what the output clamp could ever use, and the
    /// controller then takes a very long time to "unwind" that excess once the error
    /// shrinks or reverses sign — the classic integral-windup failure mode.</summary>
    public void Update(double error, double deltaTimeSeconds)
    {
        var dt = Math.Max(deltaTimeSeconds, 1e-6);

        _integral += error * dt;
        if (IntegralGain > 0.0)
        {
            var maxIntegral = OutputMax / IntegralGain;
            var minIntegral = OutputMin / IntegralGain;
            _integral = Math.Clamp(_integral, minIntegral, maxIntegral);
        }

        var derivative = _hasPreviousError ? (error - _previousError) / dt : 0.0;
        _previousError = error;
        _hasPreviousError = true;

        var output =
            ProportionalGain * error + IntegralGain * _integral + DerivativeGain * derivative;
        Output = Math.Clamp(output, OutputMin, OutputMax);
    }

    /// <summary>Clears accumulated integral/derivative state — e.g. after a deliberate,
    /// discontinuous change to what is being controlled, so stale history doesn't bias the
    /// next <see cref="Update"/> call.</summary>
    public void Reset()
    {
        _integral = 0.0;
        _previousError = 0.0;
        _hasPreviousError = false;
    }
}
