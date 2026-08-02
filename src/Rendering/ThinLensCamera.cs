using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>Approximate dominant wavelengths (nm) of the sRGB/Rec.709 primaries — used only
/// to pick three representative bands (long/mid/short) when approximating full per-band
/// dispersion as a 3-tap red/green/blue radial warp in <see cref="CameraOpticsPass"/>,
/// since the shading pass has already integrated the full N-band spectrum into a single CIE
/// XYZ value per pixel by the time the resolve pass runs (see feature plan: "Accumulating
/// the existing N-band loop through that per-band lens offset").</summary>
public static class SensorPrimaryWavelengths
{
    public const double RedNm = 611.0;
    public const double GreenNm = 549.0;
    public const double BlueNm = 466.0;
}

/// <summary>Depth-of-field parameters for <see cref="ThinLensCamera"/>'s optional bokeh
/// blur (<see cref="CameraOpticsPass"/>): where the lens is focused, and how far the blur
/// is allowed to spread. <c>null</c> on <see cref="ThinLensCamera.DepthOfField"/> disables
/// depth of field entirely (every pixel renders in perfect focus — the pre-existing
/// behavior, and <see cref="CameraOpticsPass"/>'s zero-cost default).</summary>
public readonly struct DepthOfField
{
    /// <summary>Object distance, in millimeters, at which the lens is focused (perfectly
    /// sharp) — the thin-lens circle-of-confusion formula's $S_1$. See <see
    /// cref="Rendering.Camera.WorldUnitsToMillimeters"/> to derive this from a world-space
    /// camera-to-subject distance.</summary>
    public double FocusDistanceMm { get; }

    /// <summary>Upper bound, in screen pixels, on the bokeh blur radius — caps the
    /// per-pixel gather loop's worst-case sample count (see <see
    /// cref="BokehDepthOfField.BlurRadiusPixels"/>) and how far a fully-defocused sample
    /// (e.g. a background at optical infinity) can visually spread. 16 pixels is a
    /// moderate, clearly visible default at typical window sizes without becoming
    /// prohibitively expensive per pixel.</summary>
    public double MaxBlurRadiusPixels { get; }

    public DepthOfField(double focusDistanceMm, double maxBlurRadiusPixels = 16.0)
    {
        if (!(focusDistanceMm > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(focusDistanceMm),
                "focusDistanceMm must be positive."
            );
        if (!(maxBlurRadiusPixels > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(maxBlurRadiusPixels),
                "maxBlurRadiusPixels must be positive."
            );
        FocusDistanceMm = focusDistanceMm;
        MaxBlurRadiusPixels = maxBlurRadiusPixels;
    }
}

/// <summary>
/// An idealized thin lens with a dispersive glass, plus the sensor behind it. Per the
/// feature plan: the scene is approximated as infinitely far away, so the sensor sits
/// exactly at the lens's focal plane and every ray is nominally in perfect focus except for
/// two effects layered on top of that idealization: chromatic aberration, from the glass's
/// refractive index varying with wavelength (<see cref="Dispersion"/>), and — when <see
/// cref="DepthOfField"/> is set — genuine defocus blur for scene points away from the
/// focus plane, via <see cref="CameraOpticsPass"/>'s bokeh stage.
/// </summary>
public readonly struct ThinLensCamera
{
    /// <summary>Design focal length in mm, exact at <see cref="DesignWavelengthNm"/>.</summary>
    public double FocalLengthMm { get; }

    /// <summary>Relative aperture (f-number), $N = f / D$. Larger $N$ = smaller aperture.</summary>
    public double FNumber { get; }

    /// <summary>The lens glass's $n(\lambda)$, driving per-band chromatic dispersion.</summary>
    public IGlassDispersion Dispersion { get; }

    /// <summary>The wavelength (nm) at which <see cref="FocalLengthMm"/> is exact — the
    /// lens's design/reference wavelength. Defaults to the Fraunhofer d-line, the standard
    /// reference optical designs are specified against.</summary>
    public double DesignWavelengthNm { get; }

    /// <summary>Physical height (mm) of the sensor/film gate along the axis <see
    /// cref="FieldOfViewYRadians"/> is measured against. Defaults to 24mm, the vertical
    /// dimension of the full-frame ($36\times24\,\mathrm{mm}$) 35mm-equivalent format most lens specs (focal
    /// length, f-number) are conventionally quoted against. This — not the aperture/
    /// f-number, which only governs how much light the lens gathers (see <see
    /// cref="ApertureIrradianceFactor"/>) and how vignetting falls off (see <see
    /// cref="NaturalVignetting"/>) — is what the standard photographic angle-of-view
    /// equation actually depends on, alongside <see cref="FocalLengthMm"/>.</summary>
    public double SensorHeightMm { get; }

    /// <summary>Sensor gain, the sensor-side analogue of ISO film speed: a plain
    /// multiplicative scalar folded into the same <c>exposure</c> term the resolve pass
    /// already applies (see <see cref="EffectiveExposure"/>), not a separate code path.
    /// 1.0 = no added gain.</summary>
    public double SensorSensitivity { get; }

    /// <summary>Photon shot-noise coefficient: real sensors report a discrete photon
    /// count per photosite, and Poisson statistics make that count's standard deviation
    /// grow with the square root of the signal itself — unlike e.g. dark-current/read
    /// noise, which is signal-independent and deliberately NOT modeled here (kept a
    /// single scalar, same minimalism as <see cref="SensorSensitivity"/> rather than a
    /// full multi-term noise model). <see cref="SensorResolve.ApplyChannelShotNoise"/> is
    /// the GL-free reference; <c>sensor_resolve.glsl</c> applies the identical formula per
    /// RGB channel directly (not per dispersion tap -- dispersion's channel selection
    /// already happened upstream in <see cref="CameraOpticsPass"/> by the time
    /// <see cref="SensorPass"/> runs) -- each channel still gets an independent draw
    /// (visible per-channel color grain, not just brightness grain). 0.0 (the default) is
    /// an ideal, noiseless sensor.</summary>
    public double SensorNoiseAmount { get; }

    /// <summary>Requested scene-referred exposure (e.g. the caller's metering result —
    /// manual or auto-exposure — before the sensor's own <see cref="SensorSensitivity"/>
    /// gain is folded in). Clamped into <c>[</c><see cref="MinExposure"/><c>,</c>
    /// <see cref="MaxExposure"/><c>]</c> at construction, the same way a physical camera's
    /// metering can request any exposure but the hardware only supports a bounded operating
    /// range — it doesn't refuse to shoot outside that range, the shot just clips to the
    /// boundary and comes out over/under-exposed. Unlike the other constructor arguments
    /// (fixed hardware specs, invalid values rejected outright), an out-of-range
    /// <c>exposure</c> is a valid request that legitimately clips rather than an error.
    /// Defaults to <c>[0, +Infinity)</c> — unbounded, i.e. no clipping — unless the caller
    /// opts in to a narrower interval.</summary>
    public double Exposure { get; }

    /// <summary>Lower bound of the camera's supported <see cref="Exposure"/> interval — the
    /// sensor-side analogue of a camera's minimum ISO/shutter-speed combination. See
    /// <see cref="Exposure"/>.</summary>
    public double MinExposure { get; }

    /// <summary>Upper bound of the camera's supported <see cref="Exposure"/> interval — the
    /// sensor-side analogue of a camera's maximum ISO/shutter-speed combination. See
    /// <see cref="Exposure"/>.</summary>
    public double MaxExposure { get; }

    /// <summary>The sensor's tone-mapping response curve (HDR scene-referred → display-
    /// referred), applied by <see cref="SensorPass"/>/<see cref="SensorResolve"/>
    /// — a property of the camera/sensor model, same as <see cref="Exposure"/>, not of the
    /// pass that happens to evaluate it.</summary>
    public ToneMapOperator ToneMapper { get; }

    /// <summary>Optional depth-of-field bokeh blur — see <see cref="Rendering.DepthOfField"/>.
    /// <c>null</c> (the default) disables it: every pixel renders in perfect focus, same as
    /// before this property existed.</summary>
    public DepthOfField? DepthOfField { get; }

    public ThinLensCamera(
        double focalLengthMm,
        double fNumber,
        IGlassDispersion dispersion,
        double designWavelengthNm = FraunhoferLines.DLineNm,
        double sensorHeightMm = 24.0,
        double sensorSensitivity = 1.0,
        double sensorNoiseAmount = 0.0,
        double exposure = 1.0,
        double minExposure = 0.0,
        double maxExposure = double.PositiveInfinity,
        ToneMapOperator toneMapper = ToneMapOperator.Reinhard,
        DepthOfField? depthOfField = null
    )
    {
        if (!(focalLengthMm > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(focalLengthMm),
                "focalLengthMm must be positive."
            );
        if (!(fNumber > 0.0))
            throw new ArgumentOutOfRangeException(nameof(fNumber), "fNumber must be positive.");
        if (!(sensorHeightMm > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(sensorHeightMm),
                "sensorHeightMm must be positive."
            );
        if (!(sensorSensitivity > 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(sensorSensitivity),
                "sensorSensitivity must be positive."
            );
        if (!(sensorNoiseAmount >= 0.0))
            throw new ArgumentOutOfRangeException(
                nameof(sensorNoiseAmount),
                "sensorNoiseAmount must be >= 0."
            );
        if (!(exposure >= 0.0))
            throw new ArgumentOutOfRangeException(nameof(exposure), "exposure must be >= 0.");
        if (!(minExposure >= 0.0))
            throw new ArgumentOutOfRangeException(nameof(minExposure), "minExposure must be >= 0.");
        if (!(maxExposure >= minExposure))
            throw new ArgumentOutOfRangeException(
                nameof(maxExposure),
                "maxExposure must be >= minExposure."
            );

        FocalLengthMm = focalLengthMm;
        FNumber = fNumber;
        Dispersion = dispersion ?? throw new ArgumentNullException(nameof(dispersion));
        DesignWavelengthNm = designWavelengthNm;
        SensorHeightMm = sensorHeightMm;
        SensorSensitivity = sensorSensitivity;
        SensorNoiseAmount = sensorNoiseAmount;
        MinExposure = minExposure;
        MaxExposure = maxExposure;
        Exposure = Math.Clamp(exposure, minExposure, maxExposure);
        ToneMapper = toneMapper;
        DepthOfField = depthOfField;
    }

    /// <summary>Clear-aperture (entrance pupil) diameter in mm, $D = f / N$.</summary>
    public double ApertureDiameterMm => FocalLengthMm / FNumber;

    /// <summary>Vertical angle of view: the angle subtended at the lens by the sensor's
    /// height, $\theta = 2\arctan\left(\dfrac{h}{2f}\right)$, where $h$ is <see cref="SensorHeightMm"/> and $f$ is <see cref="FocalLengthMm"/> —
    /// the standard photographic field-of-view equation. Deliberately NOT a function of
    /// <see cref="FNumber"/>/<see cref="ApertureDiameterMm"/>: aperture and sensor size are
    /// independent physical dimensions of a real lens/camera (aperture only governs how
    /// much light passes through and how <see cref="NaturalVignetting"/> falls off, not how
    /// wide a scene angle the sensor captures).</summary>
    public double FieldOfViewYRadians => 2.0 * Math.Atan(SensorHeightMm / (2.0 * FocalLengthMm));

    /// <summary>On-axis radiance-to-irradiance conversion factor for an f-number of
    /// <paramref name="fNumber"/>, from the thin-lens exposure equation
    /// $E = \dfrac{L \pi D^2}{4 f^2} = \dfrac{L \pi}{4 N^2}$ ($D = f / N$ is the entrance-pupil
    /// diameter) — the actual physical link between how bright the scene is (radiance)
    /// and how much energy the lens delivers per unit sensor area (irradiance). A larger
    /// aperture (smaller N) gathers more light, exactly like opening up the f-stop on a
    /// real camera.</summary>
    public static double ApertureIrradianceFactorForFNumber(double fNumber) =>
        Math.PI / (4.0 * fNumber * fNumber);

    /// <summary>See <see cref="ApertureIrradianceFactorForFNumber"/>, evaluated at this
    /// lens's own <see cref="FNumber"/>.</summary>
    public double ApertureIrradianceFactor => ApertureIrradianceFactorForFNumber(FNumber);

    /// <summary>
    /// The lens's effective focal length at <paramref name="wavelengthNm"/>. Per the
    /// thin-lens maker's equation $\dfrac{1}{f} = (n-1)\left(\dfrac{1}{R_1} - \dfrac{1}{R_2}\right)$,
    /// the lens curvature $(1/R_1 - 1/R_2)$
    /// is fixed by the physical glass shape, so for a fixed shape $f$ is inversely
    /// proportional to $(n(\lambda) - 1)$; scaling by the ratio at the design wavelength gives the
    /// per-band focal length without needing the individual surface radii:
    /// $f(\lambda) = f_{\text{design}} \cdot (n_{\text{design}} - 1) / (n(\lambda) - 1)$.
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
    /// $h = f \tan(\text{fieldAngle})$, so $h(\lambda)/h_{\text{design}} = f(\lambda)/f_{\text{design}}$. Exactly 1 at
    /// <see cref="DesignWavelengthNm"/> (on-axis stays sharp/un-fringed there); departs from
    /// 1 off the design wavelength, growing the chromatic offset with field angle — this is
    /// the factor <see cref="CameraOpticsPass"/> uses to warp its per-channel sample UV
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

    /// <summary><see cref="SensorSensitivity"/> folded into <see cref="Exposure"/> as a
    /// single combined term — the ISO-like gain rides the same term the tone mapper already
    /// reads, per the feature plan.</summary>
    public double EffectiveExposure() => Exposure * SensorSensitivity;

    /// <summary>
    /// Natural (off-axis illumination falloff) vignetting under the standard $\cos^4$ law: the
    /// irradiance reaching the sensor falls off as $\cos^4$ of the ray's angle from the optical
    /// axis, purely from the projected geometry of the entrance pupil as seen off-axis — the
    /// classic closed-form approximation for radial vignetting on a simple lens. This is a
    /// *relative* falloff (1 on-axis); see <see cref="ApertureIrradianceFactor"/> for the
    /// absolute on-axis radiance-to-irradiance factor it multiplies. Both are radiometric
    /// quantities that belong on scene radiance BEFORE tone mapping/OETF (<see
    /// cref="SpectralResolve"/>) — multiplying them onto an already tone-mapped/sRGB-encoded
    /// color is dimensionally wrong (display-referred values aren't linear light, so scaling
    /// them doesn't correspond to reducing incident energy).
    /// </summary>
    public static double NaturalVignetting(double fieldAngleRadians)
    {
        var c = Math.Cos(fieldAngleRadians);
        var c2 = c * c;
        return c2 * c2;
    }

    /// <summary>Full on-axis radiometric gain from scene radiance to sensor irradiance to
    /// exposed energy: the lens's light-gathering factor (<see
    /// cref="ApertureIrradianceFactor"/>) times the exposure time/sensitivity gain (<see
    /// cref="EffectiveExposure"/>). Off-axis, the resolve pass multiplies this further by
    /// <see cref="NaturalVignetting"/> at that pixel's field angle — kept separate here
    /// because it varies per pixel while this term is constant for the whole frame. The
    /// per-pixel sensor area ($dS$ in $E \cdot dS \cdot T$) is a fixed sensor property
    /// folded into <see cref="SensorSensitivity"/>'s calibration, same as a real sensor's
    /// photosite area affects its native ISO rating.</summary>
    public double SensorExposureGain() => ApertureIrradianceFactor * EffectiveExposure();

    /// <summary>Returns a copy of this lens with only <see cref="Exposure"/> replaced
    /// (still clamped to <see cref="MinExposure"/>/<see cref="MaxExposure"/>) — every other
    /// optics/sensor property (focal length, f-number, dispersion, sensitivity, tone
    /// mapper, ...) carries over unchanged. <see cref="ThinLensCamera"/> has no settable
    /// properties (it's an immutable value type, matching a physical lens's fixed specs),
    /// so a per-frame <see cref="AutoExposure"/> controller uses this instead of a
    /// <c>with</c> expression to
    /// produce each frame's updated lens.</summary>
    public ThinLensCamera WithExposure(double exposure) =>
        new(
            FocalLengthMm,
            FNumber,
            Dispersion,
            DesignWavelengthNm,
            SensorHeightMm,
            SensorSensitivity,
            SensorNoiseAmount,
            exposure,
            MinExposure,
            MaxExposure,
            ToneMapper,
            DepthOfField
        );

    /// <summary>Returns a copy of this lens with only <see cref="DepthOfField"/> replaced —
    /// every other property carries over unchanged. See <see cref="WithExposure"/> for why
    /// <see cref="ThinLensCamera"/> uses this pattern instead of a <c>with</c> expression.
    /// </summary>
    public ThinLensCamera WithDepthOfField(DepthOfField? depthOfField) =>
        new(
            FocalLengthMm,
            FNumber,
            Dispersion,
            DesignWavelengthNm,
            SensorHeightMm,
            SensorSensitivity,
            SensorNoiseAmount,
            Exposure,
            MinExposure,
            MaxExposure,
            ToneMapper,
            depthOfField
        );
}
