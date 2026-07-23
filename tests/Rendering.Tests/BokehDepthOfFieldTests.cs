using System;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class BokehDepthOfFieldTests
{
    [Fact]
    public void LinearizeDepth_HardwareZeroAtNdcMinusOne_ReturnsNear()
    {
        var depth = BokehDepthOfField.LinearizeDepth(hardwareDepth01: 0.0, near: 1.0, far: 100.0);

        Assert.Equal(1.0, depth, 9);
    }

    [Fact]
    public void LinearizeDepth_HardwareOneAtNdcOne_ReturnsFar()
    {
        var depth = BokehDepthOfField.LinearizeDepth(hardwareDepth01: 1.0, near: 1.0, far: 100.0);

        Assert.Equal(100.0, depth, 9);
    }

    [Fact]
    public void LinearizeDepth_Midpoint_MatchesHandComputedReference()
    {
        // hardwareDepth01 = 0.5 -> ndcZ = 0.0 -> 2*near*far / (far + near - 0) = 200/101.
        var depth = BokehDepthOfField.LinearizeDepth(hardwareDepth01: 0.5, near: 1.0, far: 100.0);

        Assert.Equal(200.0 / 101.0, depth, 4);
    }

    [Fact]
    public void CircleOfConfusion_ObjectAtFocusDistance_IsZero()
    {
        var coc = BokehDepthOfField.CircleOfConfusion(
            focalLength: 50.0,
            apertureDiameter: 17.86,
            focusDistance: 5000.0,
            objectDistance: 5000.0
        );

        Assert.Equal(0.0, coc, 9);
    }

    [Fact]
    public void CircleOfConfusion_ObjectFartherThanFocus_IsPositive()
    {
        var coc = BokehDepthOfField.CircleOfConfusion(
            focalLength: 50.0,
            apertureDiameter: 17.86,
            focusDistance: 5000.0,
            objectDistance: 40000.0
        );

        Assert.True(coc > 0.0);
    }

    [Fact]
    public void CircleOfConfusion_ObjectCloserThanFocus_IsPositive()
    {
        var coc = BokehDepthOfField.CircleOfConfusion(
            focalLength: 50.0,
            apertureDiameter: 17.86,
            focusDistance: 5000.0,
            objectDistance: 1000.0
        );

        Assert.True(coc > 0.0);
    }

    [Fact]
    public void CircleOfConfusion_LargerApertureDiameter_ProducesLargerBlur()
    {
        // Same focus/object distances, only the aperture differs -- a wider aperture must
        // produce a larger circle of confusion (a faster lens has shallower depth of field).
        var narrow = BokehDepthOfField.CircleOfConfusion(
            focalLength: 50.0,
            apertureDiameter: 6.25, // f/8
            focusDistance: 5000.0,
            objectDistance: 40000.0
        );
        var wide = BokehDepthOfField.CircleOfConfusion(
            focalLength: 50.0,
            apertureDiameter: 35.7, // f/1.4
            focusDistance: 5000.0,
            objectDistance: 40000.0
        );

        Assert.True(wide > narrow);
    }

    [Fact]
    public void BlurRadiusPixels_ClampsToMaxBlurRadiusPixels()
    {
        var radius = BokehDepthOfField.BlurRadiusPixels(
            circleOfConfusion: 1000.0, // absurdly large, must clamp
            sensorHeight: 24.0,
            viewportHeightPixels: 600,
            maxBlurRadiusPixels: 16.0
        );

        Assert.Equal(16.0, radius, 9);
    }

    [Fact]
    public void BlurRadiusPixels_ZeroCircleOfConfusion_IsZero()
    {
        var radius = BokehDepthOfField.BlurRadiusPixels(
            circleOfConfusion: 0.0,
            sensorHeight: 24.0,
            viewportHeightPixels: 600,
            maxBlurRadiusPixels: 16.0
        );

        Assert.Equal(0.0, radius, 9);
    }
}
