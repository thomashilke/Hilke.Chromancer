using System;
using System.IO;
using System.Reflection;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

public class SpectralImageSourceTests
{
    // Fixtures/gradient.png: a 2x2 image with known sRGB pixels laid out row-major,
    // top-to-bottom: (white, black) / (red, mid-gray). Generated once at authoring time
    // (not by the test) so this exercises the real PNG decode path via StbImageSharp, not
    // just the numeric upsampling.
    private static readonly string FixturePath = Path.Combine(
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!,
        "Fixtures",
        "gradient.png"
    );

    [Fact]
    public void LdrImage_Load_DecodesKnownPixelsFromDisk()
    {
        var image = LdrImage.Load(FixturePath);

        Assert.Equal(2, image.Width);
        Assert.Equal(2, image.Height);

        Assert.Equal((255, 255, 255), Pixel(image, 0));
        Assert.Equal((0, 0, 0), Pixel(image, 1));
        Assert.Equal((255, 0, 0), Pixel(image, 2));
        Assert.Equal((128, 128, 128), Pixel(image, 3));
    }

    private static (byte r, byte g, byte b) Pixel(LdrImage image, int texel) =>
        (image.Rgba[texel * 4 + 0], image.Rgba[texel * 4 + 1], image.Rgba[texel * 4 + 2]);

    [Fact]
    public void Upsample_ProducesThreeCoefficientsPerTexel()
    {
        var image = LdrImage.Load(FixturePath);

        var data = SpectralImageSource.Upsample(image, SpectralRange.Default);

        Assert.Equal(2, data.Width);
        Assert.Equal(2, data.Height);
        Assert.Equal(2 * 2 * 3, data.Coefficients.Length);
    }

    [Fact]
    public void Upsample_IdenticalPixelColors_ProduceIdenticalCoefficients()
    {
        // 2x1 image, both texels pure red: proves the color-keyed fit cache in
        // SpectralImageSource returns the exact same fit rather than merely a
        // numerically-close one.
        var rgba = new byte[] { 255, 0, 0, 255, 255, 0, 0, 255 };
        var image = new LdrImage(2, 1, rgba);

        var data = SpectralImageSource.Upsample(image, SpectralRange.Default);

        Assert.Equal(data.Coefficients[0], data.Coefficients[3]);
        Assert.Equal(data.Coefficients[1], data.Coefficients[4]);
        Assert.Equal(data.Coefficients[2], data.Coefficients[5]);
    }

    [Fact]
    public void Upsample_WhiteTexel_ReintegratesToD65WhitePoint()
    {
        var rgba = new byte[] { 255, 255, 255, 255 };
        var image = new LdrImage(1, 1, rgba);
        var range = SpectralRange.Default;

        var data = SpectralImageSource.Upsample(image, range);
        var polynomial = new SigmoidPolynomial(
            data.Coefficients[0],
            data.Coefficients[1],
            data.Coefficients[2]
        );

        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var normalization = (illuminant * cmf.YBar).Integrate();
        var xyz = cmf.Integrate(polynomial.ToDistribution(range) * illuminant);
        var (x, y) = new CieXyz(
            xyz.X / normalization,
            xyz.Y / normalization,
            xyz.Z / normalization
        ).Chromaticity;

        Assert.Equal(0.3127, x, 2);
        Assert.Equal(0.3290, y, 2);
    }
}
