using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class AtmosphereSkyTextureTests
{
    [Fact]
    public void ComputeViewParameters_StraightUpDirection_HasViewCosZenithOfOne()
    {
        var sun = Vector3.Normalize(new Vector3(0.4f, 0.6f, 1f));

        var (viewCosZenith, _) = AtmosphereSkyTexture.ComputeViewParameters(Vector3.UnitY, sun);

        Assert.Equal(1.0, viewCosZenith, 6);
    }

    [Fact]
    public void ComputeViewParameters_DirectionAlignedWithSunAzimuth_HasAzimuthCosOfOne()
    {
        var sun = Vector3.Normalize(new Vector3(1f, 0.5f, 0f));
        // Same horizontal azimuth as the sun (its horizontal projection normalized), a
        // different zenith angle -- azimuth cosine should still read ~1.
        var direction = Vector3.Normalize(new Vector3(1f, 0f, 0f));

        var (_, sunRelativeAzimuthCos) = AtmosphereSkyTexture.ComputeViewParameters(direction, sun);

        Assert.Equal(1.0, sunRelativeAzimuthCos, 5);
    }

    [Fact]
    public void ComputeViewParameters_DirectionPerpendicularToSunAzimuth_HasAzimuthCosOfZero()
    {
        var sun = Vector3.Normalize(new Vector3(1f, 0.5f, 0f)); // horizontal projection along +X
        var direction = Vector3.Normalize(new Vector3(0f, 0.5f, 1f)); // horizontal projection along +Z

        var (_, sunRelativeAzimuthCos) = AtmosphereSkyTexture.ComputeViewParameters(direction, sun);

        Assert.Equal(0.0, sunRelativeAzimuthCos, 5);
    }

    [Fact]
    public void ComputeViewParameters_StraightUpDirection_DegenerateAzimuthDefaultsToOne_NotNaN()
    {
        var sun = Vector3.Normalize(new Vector3(0.4f, 0.6f, 1f));

        var (_, sunRelativeAzimuthCos) = AtmosphereSkyTexture.ComputeViewParameters(
            Vector3.UnitY,
            sun
        );

        Assert.False(double.IsNaN(sunRelativeAzimuthCos));
        Assert.Equal(1.0, sunRelativeAzimuthCos, 9);
    }

    [Fact]
    public void ComputeViewParameters_SunStraightUp_DegenerateAzimuthDefaultsToOne_NotNaN()
    {
        var direction = Vector3.Normalize(new Vector3(1f, 0.2f, 0f));

        var (_, sunRelativeAzimuthCos) = AtmosphereSkyTexture.ComputeViewParameters(
            direction,
            Vector3.UnitY
        );

        Assert.False(double.IsNaN(sunRelativeAzimuthCos));
        Assert.Equal(1.0, sunRelativeAzimuthCos, 9);
    }
}
