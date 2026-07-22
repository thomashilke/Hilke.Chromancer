using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

public class EnvironmentIrradianceMapTests
{
    [Fact]
    public void Convolve_UniformColorSource_ReintegratesToTheSameChromaticityAsDirectFit()
    {
        // A uniform-radiance environment's cosine-weighted hemisphere irradiance, divided by
        // pi, reproduces that same color exactly (integral of cosTheta dOmega over a
        // hemisphere is pi) -- this is the physically-grounded invariant this test checks,
        // not a recorded snapshot.
        var rgba = new byte[64 * 32 * 4];
        for (var texel = 0; texel < 64 * 32; texel++)
        {
            rgba[texel * 4 + 0] = 200;
            rgba[texel * 4 + 1] = 120;
            rgba[texel * 4 + 2] = 40;
            rgba[texel * 4 + 3] = 255;
        }
        var source = new LdrImage(64, 32, rgba);
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);

        var data = EnvironmentIrradianceMap.Convolve(source, 4, 2, range);
        var convolvedPolynomial = new SigmoidPolynomial(
            data.Coefficients[0],
            data.Coefficients[1],
            data.Coefficients[2]
        );

        var directPolynomial = RgbSpectralUpsampling.Fit(
            RgbSpectralUpsampling.SrgbToLinear(200 / 255.0),
            RgbSpectralUpsampling.SrgbToLinear(120 / 255.0),
            RgbSpectralUpsampling.SrgbToLinear(40 / 255.0),
            range,
            cmf,
            illuminant
        );

        var normalization = (illuminant * cmf.YBar).Integrate();

        var (convolvedX, convolvedY) = Chromaticity(
            convolvedPolynomial,
            range,
            cmf,
            illuminant,
            normalization
        );
        var (directX, directY) = Chromaticity(
            directPolynomial,
            range,
            cmf,
            illuminant,
            normalization
        );

        Assert.Equal(directX, convolvedX, 2);
        Assert.Equal(directY, convolvedY, 2);
    }

    private static (double X, double Y) Chromaticity(
        SigmoidPolynomial polynomial,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution illuminant,
        double normalization
    )
    {
        var xyz = cmf.Integrate(polynomial.ToDistribution(range) * illuminant);
        return new CieXyz(
            xyz.X / normalization,
            xyz.Y / normalization,
            xyz.Z / normalization
        ).Chromaticity;
    }

    [Fact]
    public void Convolve_ProducesExpectedDestinationDimensions()
    {
        var rgba = new byte[8 * 4 * 4];
        for (var texel = 0; texel < 8 * 4; texel++)
        {
            rgba[texel * 4 + 0] = 128;
            rgba[texel * 4 + 1] = 64;
            rgba[texel * 4 + 2] = 200;
            rgba[texel * 4 + 3] = 255;
        }
        var source = new LdrImage(8, 4, rgba);

        var data = EnvironmentIrradianceMap.Convolve(source, 6, 3, SpectralRange.Default);

        Assert.Equal(6, data.Width);
        Assert.Equal(3, data.Height);
        Assert.Equal(6 * 3 * 3, data.Coefficients.Length);
    }
}
