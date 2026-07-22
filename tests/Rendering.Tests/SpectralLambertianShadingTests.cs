using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class SpectralLambertianShadingTests
{
    // Published CIE D65 white point (ISO/CIE 11664-2:2022 / IEC 61966-2-1), same reference
    // Hilke.Chromancer.Spectral.Tests.CieObserverTests validates the raw CMF/illuminant integration against.
    private const double D65WhitePointX = 0.3127;
    private const double D65WhitePointY = 0.3290;

    [Fact]
    public void Shade_FlatReflectance_ChromaticityMatchesIlluminantWhitePoint()
    {
        // A spectrally flat (wavelength-independent) reflector doesn't change the shape of
        // the reflected spectrum, only its overall scale -- the reflected light's
        // chromaticity should equal the illuminant's, exactly what a real Lambertian white
        // diffuser under D65 is expected to look like ("Validate on a single Lambertian
        // sphere under a known illuminant: output chromaticity should match the expected
        // value analytically" per the feature plan).
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var reflectance = SpectralDistribution.Constant(range, 1.0);

        var xyz = SpectralLambertianShading.Shade(illuminant, reflectance, 1.0, cmf);
        var (x, y) = xyz.Chromaticity;

        Assert.Equal(D65WhitePointX, x, 2);
        Assert.Equal(D65WhitePointY, y, 2);
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(0.6)]
    [InlineData(1.0)]
    public void Shade_ChromaticityIndependentOfReflectanceMagnitude(double albedo)
    {
        // Scaling a flat reflectance only scales luminance, never chromaticity -- this is
        // what lets a uniform (but non-white) Lambertian sphere still read as "D65-lit"
        // everywhere on its surface regardless of local shading intensity.
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var reflectance = SpectralDistribution.Constant(range, albedo);

        var xyz = SpectralLambertianShading.Shade(illuminant, reflectance, 1.0, cmf);
        var (x, y) = xyz.Chromaticity;

        Assert.Equal(D65WhitePointX, x, 2);
        Assert.Equal(D65WhitePointY, y, 2);
    }

    [Fact]
    public void Shade_ChromaticityIndependentOfCosineTerm()
    {
        // The cosine (Lambertian falloff) term is a pure scalar multiplier on radiance, so
        // it must not shift chromaticity either -- every point on the sphere should share
        // the same hue, only differing in brightness.
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var reflectance = SpectralDistribution.Constant(range, 0.6);

        var bright = SpectralLambertianShading.Shade(illuminant, reflectance, 1.0, cmf);
        var dim = SpectralLambertianShading.Shade(illuminant, reflectance, 0.3, cmf);

        var (brightX, brightY) = bright.Chromaticity;
        var (dimX, dimY) = dim.Chromaticity;

        Assert.Equal(brightX, dimX, 6);
        Assert.Equal(brightY, dimY, 6);
        Assert.True(bright.Luminance > dim.Luminance);
    }

    [Fact]
    public void Shade_ZeroCosineTerm_ProducesZeroXyz()
    {
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var reflectance = SpectralDistribution.Constant(range, 0.6);

        var xyz = SpectralLambertianShading.Shade(illuminant, reflectance, 0.0, cmf);

        Assert.Equal(CieXyz.Zero, xyz);
    }
}
