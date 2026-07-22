using System.Numerics;
using Hilke.Chromancer.Assets;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

public class EquirectangularMappingTests
{
    [Theory]
    [InlineData(0.5, 0.5)]
    [InlineData(0.0, 0.25)]
    [InlineData(0.75, 0.9)]
    [InlineData(0.1, 0.6)]
    public void RoundTrips_ThroughDirection(double u, double v)
    {
        var direction = EquirectangularMapping.UvToDirection(u, v);
        var (roundTrippedU, roundTrippedV) = EquirectangularMapping.DirectionToUv(direction);

        Assert.Equal(u, roundTrippedU, 6);
        Assert.Equal(v, roundTrippedV, 6);
    }

    [Fact]
    public void UvToDirection_Center_FacesNegativeZ()
    {
        var direction = EquirectangularMapping.UvToDirection(0.5, 0.5);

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
        var direction = EquirectangularMapping.UvToDirection(u, 0.0);

        Assert.Equal(Vector3.UnitY, direction);
    }
}
