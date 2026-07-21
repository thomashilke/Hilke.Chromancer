using System;
using Rendering;
using Xunit;

namespace Rendering.Tests;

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
        var camera = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorSensitivity: 2.0);

        Assert.Equal(4.0, camera.EffectiveExposure(2.0), 9);
    }

    [Fact]
    public void EffectiveExposure_DefaultSensitivity_LeavesExposureUnchanged()
    {
        var camera = NBk7Camera();

        Assert.Equal(1.0, camera.SensorSensitivity, 9);
        Assert.Equal(3.5, camera.EffectiveExposure(3.5), 9);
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
}
