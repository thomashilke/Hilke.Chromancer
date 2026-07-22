using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class AtmosphereSunControllerTests
{
    [Fact]
    public void DirectionFromElevationAzimuth_StraightUp_ReturnsUnitY()
    {
        var direction = AtmosphereSunController.DirectionFromElevationAzimuth(
            elevationRadians: Math.PI / 2.0,
            azimuthRadians: 0.7 // azimuth is undefined at the zenith -- must not leak in
        );

        Assert.Equal(0.0, direction.X, 6);
        Assert.Equal(1.0, direction.Y, 6);
        Assert.Equal(0.0, direction.Z, 6);
    }

    [Fact]
    public void DirectionFromElevationAzimuth_ZeroElevationZeroAzimuth_PointsAlongPositiveZ()
    {
        // Matches ComputeViewParameters' convention: azimuth 0 lies along +Z (see its
        // Vector3.UnitZ-relative sunHoriz/dirHoriz projections).
        var direction = AtmosphereSunController.DirectionFromElevationAzimuth(0.0, 0.0);

        Assert.Equal(new Vector3(0f, 0f, 1f), direction);
    }

    [Theory]
    [InlineData(0.3, 0.9)]
    [InlineData(-0.2, -1.7)]
    [InlineData(1.1, 2.8)]
    public void DirectionFromElevationAzimuth_IsExactInverseOf_AsinAtan2(
        double elevationRadians,
        double azimuthRadians
    )
    {
        var direction = AtmosphereSunController.DirectionFromElevationAzimuth(
            elevationRadians,
            azimuthRadians
        );

        var recoveredElevation = Math.Asin(Math.Clamp(direction.Y, -1.0, 1.0));
        var recoveredAzimuth = Math.Atan2(direction.X, direction.Z);

        Assert.Equal(elevationRadians, recoveredElevation, 6);
        Assert.Equal(azimuthRadians, recoveredAzimuth, 6);
    }

    [Fact]
    public void DirectionFromElevationAzimuth_MatchesProgramsOriginalStartupSunDirection()
    {
        // Program.OnLoad seeds _sunElevationRadians/_sunAzimuthRadians from this exact
        // vector via Asin/Atan2 so the first rendered frame is unchanged by arrow-key
        // control existing -- this test locks in that round-trip.
        var originalSunDirection = Vector3.Normalize(new Vector3(0.4f, 0.6f, 1f));
        var elevation = Math.Asin(Math.Clamp(originalSunDirection.Y, -1.0, 1.0));
        var azimuth = Math.Atan2(originalSunDirection.X, originalSunDirection.Z);

        var reconstructed = AtmosphereSunController.DirectionFromElevationAzimuth(
            elevation,
            azimuth
        );

        Assert.Equal(originalSunDirection.X, reconstructed.X, 5);
        Assert.Equal(originalSunDirection.Y, reconstructed.Y, 5);
        Assert.Equal(originalSunDirection.Z, reconstructed.Z, 5);
    }

    [Theory]
    [InlineData(0.1, 0.2)]
    [InlineData(1.0, -2.5)]
    public void DirectionFromElevationAzimuth_AlwaysReturnsUnitLength(
        double elevationRadians,
        double azimuthRadians
    )
    {
        var direction = AtmosphereSunController.DirectionFromElevationAzimuth(
            elevationRadians,
            azimuthRadians
        );

        Assert.Equal(1.0, direction.Length(), 5);
    }
}
