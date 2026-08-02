using System;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public sealed class SolarPositionTests
{
    private const double Tolerance = 1e-9;

    [Fact]
    public void SolarNoonAtEquator_SunIsOverhead()
    {
        var angles = SolarPosition.FromLatitudeAndTimeOfDay(
            latitudeDegrees: 0.0,
            timeOfDayHours: 12.0
        );

        Assert.Equal(Math.PI / 2.0, angles.ElevationRadians, Tolerance);
    }

    [Theory]
    [InlineData(-89.0)]
    [InlineData(-45.0)]
    [InlineData(0.0)]
    [InlineData(30.0)]
    [InlineData(60.0)]
    [InlineData(89.0)]
    public void SolarNoon_ElevationEqualsNinetyMinusLatitude(double latitudeDegrees)
    {
        var angles = SolarPosition.FromLatitudeAndTimeOfDay(latitudeDegrees, timeOfDayHours: 12.0);

        var expectedElevationRadians =
            (Math.PI / 2.0) - Math.Abs(latitudeDegrees) * Math.PI / 180.0;
        Assert.Equal(expectedElevationRadians, angles.ElevationRadians, 1e-9);
    }

    [Theory]
    [InlineData(-60.0)]
    [InlineData(0.0)]
    [InlineData(45.0)]
    [InlineData(89.0)]
    public void SunriseAndSunset_ElevationIsZeroAtEquinox(double latitudeDegrees)
    {
        var sunrise = SolarPosition.FromLatitudeAndTimeOfDay(latitudeDegrees, timeOfDayHours: 6.0);
        var sunset = SolarPosition.FromLatitudeAndTimeOfDay(latitudeDegrees, timeOfDayHours: 18.0);

        Assert.Equal(0.0, sunrise.ElevationRadians, Tolerance);
        Assert.Equal(0.0, sunset.ElevationRadians, Tolerance);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(6.0)]
    [InlineData(23.0)]
    public void AtThePole_ElevationIsZeroForEveryHour(double timeOfDayHours)
    {
        var angles = SolarPosition.FromLatitudeAndTimeOfDay(latitudeDegrees: 90.0, timeOfDayHours);

        Assert.Equal(0.0, angles.ElevationRadians, Tolerance);
    }

    [Fact]
    public void Azimuth_SweepsMonotonicallyWithTimeOfDay_AsTheHourAngle()
    {
        var morning = SolarPosition.FromLatitudeAndTimeOfDay(
            latitudeDegrees: 40.0,
            timeOfDayHours: 9.0
        );
        var noon = SolarPosition.FromLatitudeAndTimeOfDay(
            latitudeDegrees: 40.0,
            timeOfDayHours: 12.0
        );
        var evening = SolarPosition.FromLatitudeAndTimeOfDay(
            latitudeDegrees: 40.0,
            timeOfDayHours: 15.0
        );

        Assert.True(morning.AzimuthRadians < noon.AzimuthRadians);
        Assert.True(noon.AzimuthRadians < evening.AzimuthRadians);
        Assert.Equal(0.0, noon.AzimuthRadians, Tolerance);
    }

    [Theory]
    [InlineData(-91.0)]
    [InlineData(91.0)]
    public void OutOfRangeLatitude_Throws(double latitudeDegrees)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SolarPosition.FromLatitudeAndTimeOfDay(latitudeDegrees, timeOfDayHours: 12.0)
        );
    }
}
