using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

/// <summary>
/// Covers the genuinely-HDR overloads of <see cref="EnvironmentIrradianceMap.Convolve(HdrImage, int, int, SpectralRange)"/>
/// and <see cref="EnvironmentSpecularPrefilter.Prefilter(HdrImage, int, int, double, int, SpectralRange)"/>
/// -- the observable contract the LDR overloads' existing tests don't exercise: a source
/// radiance above 1 (the LDR overloads' implicit domain limit) must survive into
/// <see cref="SpectralTextureData.Scales"/> instead of being silently clipped.
/// </summary>
public class HdrEnvironmentTests
{
    private static readonly SpectralRange Range = SpectralRange.Default;
    private static readonly ColorMatchingFunctions Cmf = CieObserver.Resample(Range);
    private static readonly SpectralDistribution Illuminant = StandardIlluminants.D65(Range);

    private static HdrImage UniformSource(int width, int height, float r, float g, float b)
    {
        var rgb = new float[width * height * 3];
        for (var texel = 0; texel < width * height; texel++)
        {
            rgb[texel * 3 + 0] = r;
            rgb[texel * 3 + 1] = g;
            rgb[texel * 3 + 2] = b;
        }
        return new HdrImage(width, height, rgb);
    }

    [Fact]
    public void Convolve_HdrUniformSource_ReintegratesMagnitudeAboveOneViaScales()
    {
        // A uniform-radiance environment's cosine-weighted hemisphere irradiance, divided
        // by pi, reproduces that same color exactly (same physical invariant
        // EnvironmentIrradianceMapTests' LDR test checks) -- here with a radiance
        // (5, 3, 1) no LDR byte could represent, proving FitIlluminant's Scale (not a
        // clamp) is what carries it through.
        var source = UniformSource(64, 32, 5f, 3f, 1f);

        var data = EnvironmentIrradianceMap.Convolve(source, 4, 2, Range);

        Assert.NotNull(data.Scales);
        var (directPolynomial, directScale) = RgbSpectralUpsampling.FitIlluminant(
            5.0,
            3.0,
            1.0,
            Range,
            Cmf,
            Illuminant
        );

        for (var texel = 0; texel < 4 * 2; texel++)
        {
            Assert.Equal(directPolynomial.C0, data.Coefficients[texel * 3 + 0], 3);
            Assert.Equal(directPolynomial.C1, data.Coefficients[texel * 3 + 1], 3);
            Assert.Equal(directPolynomial.C2, data.Coefficients[texel * 3 + 2], 3);
            Assert.Equal(directScale, data.Scales![texel], 2);
        }

        Assert.True(directScale > 1.0, $"expected an HDR scale above 1, got {directScale}");
    }

    [Fact]
    public void Convolve_HdrSource_ProducesExpectedDestinationDimensions()
    {
        var source = UniformSource(8, 4, 0.1f, 0.8f, 0.3f);

        var data = EnvironmentIrradianceMap.Convolve(source, 6, 3, Range);

        Assert.Equal(6, data.Width);
        Assert.Equal(3, data.Height);
        Assert.Equal(6 * 3, data.Scales?.Length);
    }

    [Fact]
    public void Prefilter_HdrUniformSource_ReproducesExactlyThatRadianceRegardlessOfRoughness()
    {
        // A GGX-weighted average of a constant color is that same constant exactly (same
        // invariant EnvironmentSpecularPrefilterTests' LDR test checks) -- here with a
        // radiance (10, 6, 2) well above what an 8-bit source could represent.
        var source = UniformSource(32, 16, 10f, 6f, 2f);

        var data = EnvironmentSpecularPrefilter.Prefilter(source, 4, 2, 0.5, 32, Range);

        var (directPolynomial, directScale) = RgbSpectralUpsampling.FitIlluminant(
            10.0,
            6.0,
            2.0,
            Range,
            Cmf,
            Illuminant
        );

        Assert.NotNull(data.Scales);
        for (var texel = 0; texel < 4 * 2; texel++)
        {
            Assert.Equal(directPolynomial.C0, data.Coefficients[texel * 3 + 0], 4);
            Assert.Equal(directPolynomial.C1, data.Coefficients[texel * 3 + 1], 4);
            Assert.Equal(directPolynomial.C2, data.Coefficients[texel * 3 + 2], 4);
            Assert.Equal(directScale, data.Scales![texel], 4);
        }
    }

    [Fact]
    public void Prefilter_HdrSource_ProducesExpectedDestinationDimensions()
    {
        var source = UniformSource(8, 4, 0.2f, 1.5f, 0.4f);

        var data = EnvironmentSpecularPrefilter.Prefilter(
            source,
            6,
            3,
            roughness: 1.0,
            sampleCount: 16,
            range: Range
        );

        Assert.Equal(6, data.Width);
        Assert.Equal(3, data.Height);
        Assert.Equal(6 * 3, data.Scales?.Length);
    }
}
