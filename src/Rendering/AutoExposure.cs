using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// A controller, in the same sense <see cref="TurntableCameraController"/> is: owned and
/// driven directly by the caller, once per frame, from whatever loop already drives camera
/// navigation (see <c>App.Program</c> for the reference wiring) — not by <see cref="View"/>,
/// which only meters a frame's luminance (<see cref="View.MeasuredSceneLuminance"/>) and
/// never applies an exposure correction itself. Typical per-frame use:
/// <code>
/// camera.Lens = camera.Lens.WithExposure(
///     autoExposure.NextExposure(
///         camera.Lens.Exposure,
///         camera.Lens.SensorExposureGain(),
///         view.MeasuredSceneLuminance,
///         deltaTimeSeconds));
/// </code>
/// Drives <c>ThinLensCamera.Exposure</c> toward whatever value makes the scene's metered
/// average luminance read as <see cref="TargetLuminance"/> once exposed (i.e. before tone
/// mapping) — the same job a real camera's TTL auto-exposure meter does, keeping the
/// image's midtones at a fixed target as scene brightness varies, instead of the one-shot
/// static calibration <c>Program.OnLoad</c> used to compute once against a fixed reference
/// point. GL-free: <see cref="View.MeasuredSceneLuminance"/> (produced internally by
/// <see cref="View"/>'s <see cref="LuminanceMeteringPass"/> stage via a mipmap-downsampled
/// readback of the shading pass's XYZ render target) supplies the measured average
/// scene-referred luminance each frame; this type owns only the control law, built on a
/// general-purpose <see cref="PidController"/>.
///
/// The error the <see cref="PidController"/> tracks is in log2 (photographic "stops") of
/// exposed-luminance-over-target, not a raw linear difference: stops are the unit real
/// exposure metering and EV compensation are expressed in, and using them keeps the
/// controller's response symmetric whether the scene is currently too bright or too dark,
/// regardless of the absolute luminance scale (log space turns the "target / measured"
/// *ratio* exposure control is actually about into a *difference* a linear PID can track).
/// </summary>
public sealed class AutoExposure
{
    /// <summary>Scene-referred luminance (CIE Y), after exposure but before tone mapping,
    /// this controller steers the frame's metered average toward. 0.18 ("18% middle gray")
    /// is the standard photographic reflected-light-meter convention — the default a caller
    /// need not override unless deliberately metering for a different key.</summary>
    public double TargetLuminance { get; }

    private readonly PidController _pid;

    public AutoExposure(
        PidController pid,
        double targetLuminance = 0.18,
        double initialExposure = 1.0
    )
    {
        if (!(targetLuminance > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(targetLuminance),
                "targetLuminance must be positive."
            );

        _pid = pid ?? throw new ArgumentNullException(nameof(pid));
        TargetLuminance = targetLuminance;

        Exposure = initialExposure;
    }

    /// <summary>A reasonable default: gentle PID gains tuned for this renderer's
    /// per-frame metering cadence, targeting a touch above standard 18% gray — the
    /// constants a <see cref="View"/> constructed without an explicit
    /// <see cref="AutoExposure"/> would otherwise have to reproduce by hand.</summary>
    public static AutoExposure CreateDefault() =>
        new(
            new PidController(
                proportionalGain: 0.03,
                integralGain: 0.005,
                derivativeGain: 0.0,
                outputMin: -0.5,
                outputMax: 0.5
            ),
            targetLuminance: 0.18 * 1.5
        );

    /// <summary>Given the <paramref name="currentExposure"/> (the free parameter this
    /// returns an updated value for -- <c>ThinLensCamera.Exposure</c>), the lens's actual
    /// <paramref name="currentSensorExposureGain"/> (<c>ThinLensCamera.SensorExposureGain()</c>
    /// at that same exposure -- <see cref="SensorPass"/>'s real per-pixel
    /// multiplier, which folds in <c>ApertureIrradianceFactor</c>/<c>SensorSensitivity</c>
    /// on top of <paramref name="currentExposure"/> itself), and this frame's
    /// <paramref name="measuredSceneLuminance"/> (the raw, un-exposed average CIE Y the
    /// shading pass produced), returns the next exposure to apply — never negative.
    ///
    /// Reconstructing <c>exposedLuminance</c> from <paramref name="currentSensorExposureGain"/>
    /// rather than <paramref name="currentExposure"/> alone matters: they differ by the
    /// lens's aperture/sensitivity factors (e.g. ~10x at f/2.8), and since that factor is a
    /// fixed multiplier for a given lens, the same correction-in-stops this method computes
    /// applies equally to either quantity — so the returned <paramref name="currentExposure"/>-scaled
    /// value stays correct even though the error was measured against the gain.</summary>
    public void Update(
        double currentExposure,
        double currentSensorExposureGain,
        double measuredSceneLuminance,
        double deltaTimeSeconds
    )
    {
        var exposedLuminance =
            Math.Max(measuredSceneLuminance, 1e-6) * Math.Max(currentSensorExposureGain, 1e-6);
        var errorStops = Math.Log2(TargetLuminance / exposedLuminance);

        _pid.Update(errorStops, deltaTimeSeconds);
        var correctionStops = _pid.Output;
        Exposure = Math.Max(currentExposure * Math.Pow(2.0, correctionStops), 0.0);
    }

    public double Exposure { get; private set; }
}
