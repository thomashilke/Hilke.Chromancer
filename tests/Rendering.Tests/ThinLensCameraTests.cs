using System;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class ThinLensCameraTests
{
    private static ThinLensCamera NBk7Camera(double focalLengthMm = 50.0, double fNumber = 2.8) =>
        new(focalLengthMm, fNumber, SellmeierGlass.NBk7);

    [Fact]
    public void ApertureDiameterMm_IsFocalLengthOverFNumber()
    {
        var camera = NBk7Camera(focalLengthMm: 100.0, fNumber: 4.0);

        Assert.Equal(25.0, camera.ApertureDiameterMm, 9);
    }

    [Fact]
    public void ApertureIrradianceFactorForFNumber_MatchesThinLensExposureEquation()
    {
        // E = L * pi * D^2 / (4 * f^2) = L * pi / (4 * N^2) -- the standard thin-lens
        // radiance-to-irradiance conversion (D = f / N is the entrance-pupil diameter).
        const double fNumber = 2.0;
        var expected = Math.PI / (4.0 * fNumber * fNumber);

        Assert.Equal(expected, ThinLensCamera.ApertureIrradianceFactorForFNumber(fNumber), 9);
    }

    [Fact]
    public void ApertureIrradianceFactor_MatchesStaticFactorForOwnFNumber()
    {
        var camera = NBk7Camera(fNumber: 4.0);

        Assert.Equal(
            ThinLensCamera.ApertureIrradianceFactorForFNumber(4.0),
            camera.ApertureIrradianceFactor,
            9
        );
    }

    [Fact]
    public void ApertureIrradianceFactor_WiderAperture_SmallerFNumber_GathersMoreLight()
    {
        // Opening up the f-stop (smaller N) must let more light through -- 1/N^2 grows.
        var wideOpen = NBk7Camera(fNumber: 1.4);
        var stoppedDown = NBk7Camera(fNumber: 8.0);

        Assert.True(wideOpen.ApertureIrradianceFactor > stoppedDown.ApertureIrradianceFactor);
    }

    [Fact]
    public void Constructor_DefaultSensorHeightMm_IsFullFrame24Mm()
    {
        var camera = NBk7Camera();

        Assert.Equal(24.0, camera.SensorHeightMm, 9);
    }

    [Fact]
    public void Constructor_RejectsNonPositiveSensorHeight()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 0.0)
        );
    }

    [Fact]
    public void FieldOfViewYRadians_MatchesStandardAngleOfViewEquation()
    {
        // theta = 2 * atan(sensorHeight / (2 * focalLength)) -- the textbook photographic
        // angle-of-view formula.
        var camera = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 24.0);
        var expected = 2.0 * Math.Atan(24.0 / (2.0 * 50.0));

        Assert.Equal(expected, camera.FieldOfViewYRadians, 9);
    }

    [Fact]
    public void FieldOfViewYRadians_IndependentOfFNumber()
    {
        // Aperture/f-number governs light gathering and vignetting falloff, not the angle
        // of view -- two lenses that only differ in f-number must report the identical FOV.
        var wideOpen = new ThinLensCamera(50.0, 1.4, SellmeierGlass.NBk7, sensorHeightMm: 24.0);
        var stoppedDown = new ThinLensCamera(50.0, 16.0, SellmeierGlass.NBk7, sensorHeightMm: 24.0);

        Assert.Equal(wideOpen.FieldOfViewYRadians, stoppedDown.FieldOfViewYRadians, 9);
    }

    [Fact]
    public void FieldOfViewYRadians_LongerFocalLength_NarrowsField()
    {
        var wide = new ThinLensCamera(24.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 24.0);
        var telephoto = new ThinLensCamera(200.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 24.0);

        Assert.True(wide.FieldOfViewYRadians > telephoto.FieldOfViewYRadians);
    }

    [Fact]
    public void FieldOfViewYRadians_LargerSensor_WidensField()
    {
        var smallSensor = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 16.0);
        var largeSensor = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 36.0);

        Assert.True(largeSensor.FieldOfViewYRadians > smallSensor.FieldOfViewYRadians);
    }

    [Fact]
    public void EffectiveFocalLengthMm_AtDesignWavelength_EqualsFocalLength()
    {
        // An on-axis point at the design wavelength must stay sharp and un-fringed: the
        // effective focal length there is exactly the nominal one, by construction of the
        // maker's-equation ratio.
        var camera = NBk7Camera();

        var f = camera.EffectiveFocalLengthMm(camera.DesignWavelengthNm);

        Assert.Equal(camera.FocalLengthMm, f, 9);
    }

    [Fact]
    public void RadialMagnification_AtDesignWavelength_IsExactlyOne()
    {
        var camera = NBk7Camera();

        Assert.Equal(1.0, camera.RadialMagnification(camera.DesignWavelengthNm), 9);
    }

    [Fact]
    public void RadialMagnification_DispersesAwayFromOne_OffDesignWavelength()
    {
        // Off the design wavelength, the same field angle must land at a different sensor
        // radius per band -- that's the entire mechanism producing color fringing.
        var camera = NBk7Camera();

        var magnificationBlue = camera.RadialMagnification(FraunhoferLines.FLineNm);
        var magnificationRed = camera.RadialMagnification(FraunhoferLines.CLineNm);

        Assert.NotEqual(1.0, magnificationBlue);
        Assert.NotEqual(1.0, magnificationRed);
        Assert.NotEqual(magnificationBlue, magnificationRed);
    }

    [Fact]
    public void EffectiveFocalLengthMm_ShorterForBlueThanRed_NormalDispersion()
    {
        // Normal dispersion (n larger for blue than red) means blue light bends more and
        // converges closer to the lens -- a shorter effective focal length than red.
        var camera = NBk7Camera();

        var fBlue = camera.EffectiveFocalLengthMm(FraunhoferLines.FLineNm);
        var fRed = camera.EffectiveFocalLengthMm(FraunhoferLines.CLineNm);

        Assert.True(fBlue < fRed, $"expected blue focal length {fBlue} < red {fRed}");
    }

    [Fact]
    public void ChannelMagnification_MatchesPerWavelengthRadialMagnification()
    {
        var camera = NBk7Camera();

        var (r, g, b) = camera.ChannelMagnification();

        Assert.Equal(camera.RadialMagnification(SensorPrimaryWavelengths.RedNm), r, 9);
        Assert.Equal(camera.RadialMagnification(SensorPrimaryWavelengths.GreenNm), g, 9);
        Assert.Equal(camera.RadialMagnification(SensorPrimaryWavelengths.BlueNm), b, 9);
    }

    [Fact]
    public void EffectiveExposure_ScalesByGainFactor_SameExposureTermNoSeparatePath()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.8,
            SellmeierGlass.NBk7,
            sensorSensitivity: 2.0,
            exposure: 2.0
        );

        Assert.Equal(4.0, camera.EffectiveExposure(), 9);
    }

    [Fact]
    public void EffectiveExposure_DefaultSensitivity_LeavesExposureUnchanged()
    {
        var camera = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, exposure: 3.5);

        Assert.Equal(1.0, camera.SensorSensitivity, 9);
        Assert.Equal(3.5, camera.EffectiveExposure(), 9);
    }

    [Fact]
    public void SensorExposureGain_CombinesApertureFactorAndEffectiveExposure()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.0,
            SellmeierGlass.NBk7,
            sensorSensitivity: 2.0,
            exposure: 3.0
        );

        var expected = camera.ApertureIrradianceFactor * camera.EffectiveExposure();
        Assert.Equal(expected, camera.SensorExposureGain(), 9);
    }

    [Fact]
    public void SensorExposureGain_NarrowerAperture_ProducesSmallerGain()
    {
        // Same exposure/sensitivity, only the f-number differs: stopping down (larger N)
        // must reduce the total on-axis gain, matching real-camera exposure metering.
        var wideOpen = new ThinLensCamera(50.0, 1.4, SellmeierGlass.NBk7, exposure: 1.0);
        var stoppedDown = new ThinLensCamera(50.0, 8.0, SellmeierGlass.NBk7, exposure: 1.0);

        Assert.True(wideOpen.SensorExposureGain() > stoppedDown.SensorExposureGain());
    }

    [Fact]
    public void NaturalVignetting_OnAxis_IsOne()
    {
        Assert.Equal(1.0, ThinLensCamera.NaturalVignetting(0.0), 9);
    }

    [Fact]
    public void NaturalVignetting_MatchesClosedFormCosFourthLaw()
    {
        // cos^4(45deg) = (sqrt(2)/2)^4 = 0.25 exactly -- a clean closed-form check point.
        var vignette = ThinLensCamera.NaturalVignetting(Math.PI / 4.0);

        Assert.Equal(0.25, vignette, 9);
    }

    [Fact]
    public void NaturalVignetting_DecreasesMonotonicallyWithFieldAngle()
    {
        var near = ThinLensCamera.NaturalVignetting(0.1);
        var far = ThinLensCamera.NaturalVignetting(0.5);

        Assert.True(near > far);
        Assert.True(far > 0.0);
    }

    [Fact]
    public void Constructor_RejectsNonPositiveFocalLength()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ThinLensCamera(0.0, 2.8, SellmeierGlass.NBk7)
        );
    }

    [Fact]
    public void Constructor_RejectsNonPositiveFNumber()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ThinLensCamera(50.0, 0.0, SellmeierGlass.NBk7)
        );
    }

    [Fact]
    public void Constructor_DefaultExposureRange_IsUnboundedAndUnclamped()
    {
        var camera = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, exposure: 1_000_000.0);

        Assert.Equal(0.0, camera.MinExposure, 9);
        Assert.Equal(double.PositiveInfinity, camera.MaxExposure);
        Assert.Equal(1_000_000.0, camera.Exposure, 9);
    }

    [Fact]
    public void Constructor_ExposureAboveMax_ClampsToMax()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.8,
            SellmeierGlass.NBk7,
            exposure: 10.0,
            minExposure: 0.1,
            maxExposure: 4.0
        );

        Assert.Equal(4.0, camera.Exposure, 9);
    }

    [Fact]
    public void Constructor_ExposureBelowMin_ClampsToMin()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.8,
            SellmeierGlass.NBk7,
            exposure: 0.01,
            minExposure: 0.1,
            maxExposure: 4.0
        );

        Assert.Equal(0.1, camera.Exposure, 9);
    }

    [Fact]
    public void Constructor_ExposureWithinRange_IsUnchanged()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.8,
            SellmeierGlass.NBk7,
            exposure: 2.0,
            minExposure: 0.1,
            maxExposure: 4.0
        );

        Assert.Equal(2.0, camera.Exposure, 9);
    }

    [Fact]
    public void Constructor_RejectsNegativeExposure()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, exposure: -1.0)
        );
    }

    [Fact]
    public void Constructor_RejectsMaxExposureBelowMinExposure()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, minExposure: 4.0, maxExposure: 0.1)
        );
    }

    [Fact]
    public void Constructor_DefaultToneMapper_IsReinhard()
    {
        var camera = NBk7Camera();

        Assert.Equal(ToneMapOperator.Reinhard, camera.ToneMapper);
    }

    [Fact]
    public void Constructor_ExposesExplicitToneMapper()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.8,
            SellmeierGlass.NBk7,
            toneMapper: ToneMapOperator.Aces
        );

        Assert.Equal(ToneMapOperator.Aces, camera.ToneMapper);
    }

    [Fact]
    public void Constructor_DefaultSensorNoiseAmount_IsZero()
    {
        var camera = NBk7Camera();

        Assert.Equal(0.0, camera.SensorNoiseAmount, 9);
    }

    [Fact]
    public void Constructor_ExposesExplicitSensorNoiseAmount()
    {
        var camera = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorNoiseAmount: 0.05);

        Assert.Equal(0.05, camera.SensorNoiseAmount, 9);
    }

    [Fact]
    public void Constructor_RejectsNegativeSensorNoiseAmount()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorNoiseAmount: -0.01)
        );
    }

    [Fact]
    public void WithExposure_PreservesSensorNoiseAmount()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.8,
            SellmeierGlass.NBk7,
            sensorNoiseAmount: 0.1,
            exposure: 1.0
        );

        var updated = camera.WithExposure(2.0);

        Assert.Equal(0.1, updated.SensorNoiseAmount, 9);
        Assert.Equal(2.0, updated.Exposure, 9);
    }

    [Fact]
    public void Constructor_DefaultDepthOfField_IsNull()
    {
        var camera = NBk7Camera();

        Assert.Null(camera.DepthOfField);
    }

    [Fact]
    public void DepthOfField_Constructor_RejectsNonPositiveFocusDistance()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DepthOfField(focusDistanceMm: 0.0));
    }

    [Fact]
    public void DepthOfField_Constructor_RejectsNonPositiveMaxBlurRadius()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DepthOfField(focusDistanceMm: 5000.0, maxBlurRadiusPixels: 0.0)
        );
    }

    [Fact]
    public void DepthOfField_Constructor_DefaultMaxBlurRadiusPixels_Is16()
    {
        var dof = new DepthOfField(focusDistanceMm: 5000.0);

        Assert.Equal(16.0, dof.MaxBlurRadiusPixels, 9);
    }

    [Fact]
    public void WithDepthOfField_ReplacesOnlyDepthOfField_PreservesEverythingElse()
    {
        var camera = new ThinLensCamera(
            85.0,
            1.8,
            SellmeierGlass.NBk7,
            exposure: 2.0,
            toneMapper: ToneMapOperator.Aces
        );

        var updated = camera.WithDepthOfField(new DepthOfField(focusDistanceMm: 3000.0));

        Assert.Equal(camera.FocalLengthMm, updated.FocalLengthMm, 9);
        Assert.Equal(camera.FNumber, updated.FNumber, 9);
        Assert.Equal(camera.Dispersion, updated.Dispersion);
        Assert.Equal(camera.DesignWavelengthNm, updated.DesignWavelengthNm, 9);
        Assert.Equal(camera.SensorHeightMm, updated.SensorHeightMm, 9);
        Assert.Equal(camera.SensorSensitivity, updated.SensorSensitivity, 9);
        Assert.Equal(camera.SensorNoiseAmount, updated.SensorNoiseAmount, 9);
        Assert.Equal(camera.Exposure, updated.Exposure, 9);
        Assert.Equal(camera.MinExposure, updated.MinExposure, 9);
        Assert.Equal(camera.MaxExposure, updated.MaxExposure);
        Assert.Equal(camera.ToneMapper, updated.ToneMapper);
        Assert.Null(camera.DepthOfField);
        Assert.NotNull(updated.DepthOfField);
        Assert.Equal(3000.0, updated.DepthOfField!.Value.FocusDistanceMm, 9);
    }

    [Fact]
    public void WithExposure_PreservesDepthOfField()
    {
        var camera = new ThinLensCamera(
            50.0,
            2.8,
            SellmeierGlass.NBk7,
            exposure: 1.0,
            depthOfField: new DepthOfField(focusDistanceMm: 5000.0, maxBlurRadiusPixels: 10.0)
        );

        var updated = camera.WithExposure(2.0);

        Assert.NotNull(updated.DepthOfField);
        Assert.Equal(5000.0, updated.DepthOfField!.Value.FocusDistanceMm, 9);
        Assert.Equal(10.0, updated.DepthOfField!.Value.MaxBlurRadiusPixels, 9);
        Assert.Equal(2.0, updated.Exposure, 9);
    }
}
