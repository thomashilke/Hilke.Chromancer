using System;

namespace Rendering;

/// <summary>Approximate dominant wavelengths (nm) of the sRGB/Rec.709 primaries — used only
/// to pick three representative bands (long/mid/short) when approximating full per-band
/// dispersion as a 3-tap red/green/blue radial warp in <see cref="SpectralResolvePass"/>,
/// since the shading pass has already integrated the full N-band spectrum into a single CIE
/// XYZ value per pixel by the time the resolve pass runs (see feature plan: "Accumulating
/// the existing N-band loop through that per-band lens offset").</summary>
public static class SensorPrimaryWavelengths
{
    public const double RedNm = 611.0;
    public const double GreenNm = 549.0;
    public const double BlueNm = 466.0;
}

/// <summary>
/// An idealized thin lens with a dispersive glass, plus the sensor behind it. Per the
/// feature plan: the scene is approximated as infinitely far away, so the sensor sits
/// exactly at the lens's focal plane and every ray is nominally in perfect focus — the only
/// "defocus" this model produces is chromatic, from the glass's refractive index varying
/// with wavelength (<see cref="Dispersion"/>).
/// </summary>
public readonly struct ThinLensCamera
{
    /// <summary>Design focal length in mm, exact at <see cref="DesignWavelengthNm"/>.</summary>
    public double FocalLengthMm { get; }

    /// <summary>Relative aperture (f-number), N = f / D. Larger N = smaller aperture.</summary>
    public double FNumber { get; }

    /// <summary>The lens glass's n(λ), driving per-band chromatic dispersion.</summary>
    public IGlassDispersion Dispersion { get; }

    /// <summary>The wavelength (nm) at which <see cref="FocalLengthMm"/> is exact — the
    /// lens's design/reference wavelength. Defaults to the Fraunhofer d-line, the standard
    /// reference optical designs are specified against.</summary>
    public double DesignWavelengthNm { get; }

    /// <summary>Sensor gain, the sensor-side analogue of ISO film speed: a plain
    /// multiplicative scalar folded into the same <c>exposure</c> term the resolve pass
    /// already applies (see <see cref="EffectiveExposure"/>), not a separate code path.
    /// 1.0 = no added gain.</summary>
    public double SensorSensitivity { get; }

    public ThinLensCamera(
        double focalLengthMm,
        double fNumber,
        IGlassDispersion dispersion,
        double designWavelengthNm = FraunhoferLines.DLineNm,
        double sensorSensitivity = 1.0
    )
    {
        if (!(focalLengthMm > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(focalLengthMm),
                "focalLengthMm must be positive."
            );
        if (!(fNumber > 0.0))
            throw new ArgumentOutOfRangeException(nameof(fNumber), "fNumber must be positive.");
        if (!(sensorSensitivity > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(sensorSensitivity),
                "sensorSensitivity must be positive."
            );

        FocalLengthMm = focalLengthMm;
        FNumber = fNumber;
        Dispersion = dispersion ?? throw new ArgumentNullException(nameof(dispersion));
        DesignWavelengthNm = designWavelengthNm;
        SensorSensitivity = sensorSensitivity;
    }

    /// <summary>Clear-aperture (entrance pupil) diameter in mm, D = f / N.</summary>
    public double ApertureDiameterMm => FocalLengthMm / FNumber;

    /// <summary>
    /// The lens's effective focal length at <paramref name="wavelengthNm"/>. Per the
    /// thin-lens maker's equation 1/f = (n-1)(1/R1 - 1/R2), the lens curvature (1/R1 - 1/R2)
    /// is fixed by the physical glass shape, so for a fixed shape f is inversely
    /// proportional to (n(λ) - 1); scaling by the ratio at the design wavelength gives the
    /// per-band focal length without needing the individual surface radii:
    /// f(λ) = f_design * (n_design - 1) / (n(λ) - 1).
    /// </summary>
    public double EffectiveFocalLengthMm(double wavelengthNm)
    {
        var nDesign = Dispersion.IndexAt(DesignWavelengthNm);
        var nWavelength = Dispersion.IndexAt(wavelengthNm);
        return FocalLengthMm * (nDesign - 1.0) / (nWavelength - 1.0);
    }

    /// <summary>
    /// Radial image-position scale factor at <paramref name="wavelengthNm"/> relative to the
    /// design wavelength: for a scene point at infinity, image height on the sensor is
    /// h = f * tan(fieldAngle), so h(λ)/h_design = f(λ)/f_design. Exactly 1 at
    /// <see cref="DesignWavelengthNm"/> (on-axis stays sharp/un-fringed there); departs from
    /// 1 off the design wavelength, growing the chromatic offset with field angle — this is
    /// the factor <see cref="SpectralResolvePass"/> uses to warp its per-channel sample UV
    /// and produce plausible color fringing.
    /// </summary>
    public double RadialMagnification(double wavelengthNm) =>
        EffectiveFocalLengthMm(wavelengthNm) / FocalLengthMm;

    /// <summary>Per-channel radial magnification at the representative red/green/blue
    /// wavelengths (see <see cref="SensorPrimaryWavelengths"/>) — the 3-tap approximation of
    /// full per-band dispersion the resolve pass renders with.</summary>
    public (double r, double g, double b) ChannelMagnification() =>
        (
            RadialMagnification(SensorPrimaryWavelengths.RedNm),
            RadialMagnification(SensorPrimaryWavelengths.GreenNm),
            RadialMagnification(SensorPrimaryWavelengths.BlueNm)
        );

    /// <summary>Sensor sensitivity folded into a single combined exposure — the ISO-like
    /// gain rides the same term the tone mapper already reads, per the feature plan.</summary>
    public double EffectiveExposure(double baseExposure) => baseExposure * SensorSensitivity;

    /// <summary>
    /// Natural (off-axis illumination falloff) vignetting under the standard cos⁴ law: the
    /// irradiance reaching the sensor falls off as cos⁴ of the ray's angle from the optical
    /// axis, purely from the projected geometry of the entrance pupil as seen off-axis — the
    /// classic closed-form approximation for radial vignetting on a simple lens.
    /// </summary>
    public static double NaturalVignetting(double fieldAngleRadians)
    {
        var c = Math.Cos(fieldAngleRadians);
        var c2 = c * c;
        return c2 * c2;
    }
}
