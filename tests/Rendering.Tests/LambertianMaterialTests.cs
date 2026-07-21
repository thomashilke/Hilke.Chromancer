using Rendering;
using Spectral;
using Xunit;

namespace Rendering.Tests;

public class LambertianMaterialTests
{
    private static readonly SpectralRange Range = new(400.0, 700.0, 4);

    [Fact]
    public void Constructor_SetsReflectance()
    {
        var reflectance = SpectralDistribution.Constant(Range, 0.5);

        var material = new LambertianMaterial(reflectance);

        Assert.Equal(reflectance, material.Reflectance);
    }

    [Fact]
    public void Reflectance_IsMutable()
    {
        var material = new LambertianMaterial(SpectralDistribution.Constant(Range, 0.5));
        var updated = SpectralDistribution.Constant(Range, 0.9);

        material.Reflectance = updated;

        Assert.Equal(updated, material.Reflectance);
    }
}
