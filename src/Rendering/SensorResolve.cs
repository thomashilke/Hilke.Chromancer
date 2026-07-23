using System;
using System.Numerics;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// GL-free reference for the per-pixel math SensorPass's fragment shader
/// (<c>assets/shaders/sensor_resolve.glsl</c>) performs on CameraOpticsPass's already
/// dispersion/vignette-resolved linear RGB output: exposure, independent per-channel photon
/// shot noise, a luminance-preserving tone map (<see cref="ToneMapping"/>), and (via <see
/// cref="SpectralResolve.OetfSrgb"/>, reused rather than duplicated) the sRGB OETF.
/// Deliberately independent of <see cref="SpectralResolve"/>'s CIE-XYZ-based
/// <c>ApplySensorNoise</c>/<c>ApplyExposureAndToneMap</c> — those remain the offline
/// XYZ→sRGB bake reference for <see cref="AtmosphereEnvironmentImage"/>/
/// <see cref="HdrEnvironmentImage"/>/BrdfBench, none of which route through
/// CameraOpticsPass's XYZ→linear-RGB conversion first.
/// </summary>
public static class SensorResolve
{
    /// <summary>Rec.709/sRGB relative luminance of an already linear-sRGB-primaries color —
    /// exactly the same physical quantity as CIE Y for these primaries (the coefficients
    /// are <see cref="SpectralResolve.LinearSrgbFromXyz"/>'s middle row), re-derived from
    /// the RGB side once CameraOpticsPass has already performed that XYZ→linear-sRGB
    /// conversion upstream.</summary>
    public static double Luminance(Vector3 linearRgb) =>
        0.2126 * linearRgb.X + 0.7152 * linearRgb.Y + 0.0722 * linearRgb.Z;

    /// <summary>Independent photon shot noise for a single already-exposed linear color
    /// channel: sigma = amount * sqrt(channel) (Poisson statistics — see <see
    /// cref="ThinLensCamera.SensorNoiseAmount"/>'s doc comment), applied per R/G/B channel
    /// independently (one photosite each) rather than to a shared luminance — the
    /// per-channel-independent color grain <c>spectral_resolve.glsl</c> used to get "for
    /// free" from resolving each dispersion tap separately now needs an explicit per-channel
    /// draw here, since CameraOpticsPass has already merged the three taps into one RGB
    /// triple before this pass ever runs. Clamped to >= 0 (a photon count can't go
    /// negative). No-op when <paramref name="amount"/> &lt;= 0 or the channel has no signal.
    /// </summary>
    public static float ApplyChannelShotNoise(
        float channel,
        double amount,
        double standardNormalSample
    )
    {
        if (amount <= 0.0 || channel <= 0f)
            return channel;

        var sigma = amount * Math.Sqrt(channel);
        return (float)Math.Max(channel + sigma * standardNormalSample, 0.0);
    }

    /// <summary>Applies exposure, then independent per-channel photon shot noise (<see
    /// cref="ApplyChannelShotNoise"/>, one draw per component of
    /// <paramref name="standardNormalSamples"/>), then a luminance-preserving tone map
    /// (<see cref="Luminance"/> read/rescaled, the same Reinhard photographic-tone-
    /// reproduction trick <see cref="SpectralResolve.ApplyExposureAndToneMap"/> uses).
    /// Zero/negative luminance (after noise) maps to <see cref="Vector3.Zero"/>.</summary>
    public static Vector3 ApplyExposureAndToneMap(
        Vector3 linearRgb,
        double exposure,
        ToneMapOperator toneMapper,
        double sensorNoiseAmount,
        Vector3 standardNormalSamples
    )
    {
        var exposed = linearRgb * (float)exposure;
        var noisy = new Vector3(
            ApplyChannelShotNoise(exposed.X, sensorNoiseAmount, standardNormalSamples.X),
            ApplyChannelShotNoise(exposed.Y, sensorNoiseAmount, standardNormalSamples.Y),
            ApplyChannelShotNoise(exposed.Z, sensorNoiseAmount, standardNormalSamples.Z)
        );

        var luminance = Luminance(noisy);
        if (luminance <= 0.0)
            return Vector3.Zero;

        var mapped = ToneMapping.Apply(luminance, toneMapper);
        return noisy * (float)(mapped / luminance);
    }

    /// <summary>Full SensorPass resolve chain: exposure → per-channel shot noise → tone-map
    /// → sRGB OETF (via <see cref="SpectralResolve.OetfSrgb"/>) — the single place
    /// CameraOpticsPass's linear RGB becomes a [0, 1] display color.</summary>
    public static Vector3 Resolve(
        Vector3 linearRgb,
        double exposure,
        ToneMapOperator toneMapper,
        double sensorNoiseAmount,
        Vector3 standardNormalSamples
    ) =>
        SpectralResolve.OetfSrgb(
            ApplyExposureAndToneMap(
                linearRgb,
                exposure,
                toneMapper,
                sensorNoiseAmount,
                standardNormalSamples
            )
        );
}
