using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

public class EnvironmentSpecularPrefilterTests
{
    [Fact]
    public void Prefilter_UniformColorSource_ReproducesExactlyThatColorRegardlessOfRoughness()
    {
        // A GGX-weighted average of a constant color is that same constant --
        // sum(C*weight)/sum(weight) = C for any nonzero weights -- so this holds exactly in
        // exact arithmetic regardless of roughness or sample count. Not tuning around
        // quadrature error like EnvironmentIrradianceMapTests; the tight tolerance below
        // only guards against floating-point summation-order noise.
        var rgba = new byte[32 * 16 * 4];
        for (var texel = 0; texel < 32 * 16; texel++)
        {
            rgba[texel * 4 + 0] = 180;
            rgba[texel * 4 + 1] = 90;
            rgba[texel * 4 + 2] = 30;
            rgba[texel * 4 + 3] = 255;
        }
        var source = new LdrImage(32, 16, rgba);
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);

        var data = EnvironmentSpecularPrefilter.Prefilter(source, 4, 2, 0.5, 32, range);

        var directPolynomial = RgbSpectralUpsampling.Fit(
            RgbSpectralUpsampling.SrgbToLinear(180 / 255.0),
            RgbSpectralUpsampling.SrgbToLinear(90 / 255.0),
            RgbSpectralUpsampling.SrgbToLinear(30 / 255.0),
            range,
            cmf,
            illuminant
        );

        for (var texel = 0; texel < 4 * 2; texel++)
        {
            Assert.Equal(directPolynomial.C0, data.Coefficients[texel * 3 + 0], 4);
            Assert.Equal(directPolynomial.C1, data.Coefficients[texel * 3 + 1], 4);
            Assert.Equal(directPolynomial.C2, data.Coefficients[texel * 3 + 2], 4);
        }
    }

    [Fact]
    public void Prefilter_ProducesExpectedDestinationDimensions()
    {
        var rgba = new byte[8 * 4 * 4];
        for (var texel = 0; texel < 8 * 4; texel++)
        {
            rgba[texel * 4 + 0] = 60;
            rgba[texel * 4 + 1] = 200;
            rgba[texel * 4 + 2] = 90;
            rgba[texel * 4 + 3] = 255;
        }
        var source = new LdrImage(8, 4, rgba);

        var data = EnvironmentSpecularPrefilter.Prefilter(
            source,
            6,
            3,
            roughness: 1.0,
            sampleCount: 16,
            range: SpectralRange.Default
        );

        Assert.Equal(6, data.Width);
        Assert.Equal(3, data.Height);
    }
}
