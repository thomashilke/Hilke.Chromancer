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

    [Theory]
    [InlineData(0.5, 0.5)]
    [InlineData(0.0, 0.25)]
    [InlineData(0.75, 0.9)]
    [InlineData(0.1, 0.6)]
    [InlineData(0.5, 0.499)]
    [InlineData(0.5, 0.501)]
    public void DirectionToUv_RoundTrips_ThroughUvToDirection(double u, double v)
    {
        var direction = AtmosphereSkyTexture.UvToDirection(u, v);
        var (roundTrippedU, roundTrippedV) = AtmosphereSkyTexture.DirectionToUv(direction);

        Assert.Equal(u, roundTrippedU, 6);
        Assert.Equal(v, roundTrippedV, 6);
    }

    [Fact]
    public void UvToDirection_Center_FacesNegativeZ()
    {
        var direction = AtmosphereSkyTexture.UvToDirection(0.5, 0.5);

        Assert.Equal(0.0, direction.X, 6);
        Assert.Equal(0.0, direction.Y, 6);
        Assert.Equal(-1.0, direction.Z, 6);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.25)]
    [InlineData(0.9)]
    public void UvToDirection_TopRow_IsThePlusYPole(double u)
    {
        var direction = AtmosphereSkyTexture.UvToDirection(u, 0.0);

        Assert.Equal(0.0, direction.X, 6);
        Assert.Equal(1.0, direction.Y, 6);
        Assert.Equal(0.0, direction.Z, 6);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.25)]
    [InlineData(0.9)]
    public void UvToDirection_BottomRow_IsTheMinusYPole(double u)
    {
        var direction = AtmosphereSkyTexture.UvToDirection(u, 1.0);

        Assert.Equal(0.0, direction.X, 6);
        Assert.Equal(-1.0, direction.Y, 6);
        Assert.Equal(0.0, direction.Z, 6);
    }

    [Fact]
    public void DirectionToUv_HorizonDirection_MapsToVOfOneHalf()
    {
        var (_, v) = AtmosphereSkyTexture.DirectionToUv(new Vector3(1f, 0f, 0f));

        Assert.Equal(0.5, v, 6);
    }

    /// <summary>The whole point of the warp (see <see cref="AtmosphereSkyTexture.DirectionToUv"/>'s
    /// doc comment): at this texture's fixed 64-row resolution, the two texel centers
    /// straddling the horizon (v=31.5/64 and v=32.5/64) must be dramatically closer together
    /// in elevation angle than the two texel centers straddling a pole (v=0.5/64 and
    /// v=1.5/64) -- confirming texel density is concentrated at the horizon, not spread
    /// uniformly like the general-purpose <c>Assets.EquirectangularMapping</c>.</summary>
    [Fact]
    public void UvToDirection_TexelSpacingNearHorizon_IsMuchFinerThanNearThePole()
    {
        const int height = 64;

        var horizonBelow = AtmosphereSkyTexture.UvToDirection(0.5, 31.5 / height);
        var horizonAbove = AtmosphereSkyTexture.UvToDirection(0.5, 32.5 / height);
        var horizonElevationDeltaDegrees =
            (Math.Asin(horizonBelow.Y) - Math.Asin(horizonAbove.Y)) * 180.0 / Math.PI;

        var poleOuter = AtmosphereSkyTexture.UvToDirection(0.5, 0.5 / height);
        var poleInner = AtmosphereSkyTexture.UvToDirection(0.5, 1.5 / height);
        var poleElevationDeltaDegrees =
            (Math.Asin(poleOuter.Y) - Math.Asin(poleInner.Y)) * 180.0 / Math.PI;

        Assert.True(
            horizonElevationDeltaDegrees < poleElevationDeltaDegrees / 20.0,
            $"expected horizon spacing ({horizonElevationDeltaDegrees} deg) to be well under "
                + $"1/20th of pole spacing ({poleElevationDeltaDegrees} deg)"
        );
    }
}
