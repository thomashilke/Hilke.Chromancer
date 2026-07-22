using System;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class SpectralDistributionTests
{
    private static readonly SpectralRange Range4 = new(400.0, 800.0, 4); // 100nm bands: 450,550,650,750

    [Fact]
    public void Constant_IntegratesToValueTimesRangeWidth()
    {
        var d = SpectralDistribution.Constant(Range4, 2.0);

        // 4 bands * 100nm width * value 2.0 = integral over the full 400nm span.
        Assert.Equal(800.0, d.Integrate(), 9);
    }

    [Fact]
    public void FromFunction_SamplesAtBandCenters()
    {
        var d = SpectralDistribution.FromFunction(Range4, wl => wl);

        Assert.Equal(450.0, d[0], 9);
        Assert.Equal(550.0, d[1], 9);
        Assert.Equal(650.0, d[2], 9);
        Assert.Equal(750.0, d[3], 9);
    }

    [Fact]
    public void Addition_IsElementwise()
    {
        var a = SpectralDistribution.Constant(Range4, 1.0);
        var b = SpectralDistribution.Constant(Range4, 3.0);

        var sum = a + b;

        for (var i = 0; i < 4; i++)
            Assert.Equal(4.0, sum[i], 9);
    }

    [Fact]
    public void ScalarMultiply_ScalesEveryBand()
    {
        var a = SpectralDistribution.Constant(Range4, 2.0);

        var scaled = a * 3.0;

        for (var i = 0; i < 4; i++)
            Assert.Equal(6.0, scaled[i], 9);
    }

    [Fact]
    public void Addition_AcrossDifferentRanges_Throws()
    {
        var a = SpectralDistribution.Constant(Range4, 1.0);
        var b = SpectralDistribution.Constant(new SpectralRange(400.0, 800.0, 8), 1.0);

        Assert.Throws<InvalidOperationException>(() => _ = a + b);
    }

    [Fact]
    public void Resample_ToIdenticalRange_IsIdentity()
    {
        var d = SpectralDistribution.FromFunction(Range4, wl => wl * 2.0);

        var resampled = d.Resample(Range4);

        for (var i = 0; i < 4; i++)
            Assert.Equal(d[i], resampled[i], 9);
    }

    [Fact]
    public void Resample_LinearlyInterpolatesBetweenBandCenters()
    {
        var d = SpectralDistribution.FromFunction(Range4, wl => wl); // 450->450, 550->550, ...
        var fine = new SpectralRange(400.0, 800.0, 8); // band centers at 425,475,525,...

        var resampled = d.Resample(fine);

        // Linear source (identity function of wavelength) resampled linearly should still
        // read back (approximately) the wavelength itself, away from the clamped edges.
        for (var i = 1; i < fine.SampleCount - 1; i++)
        {
            var wl = fine.WavelengthAtNm(i);
            Assert.Equal(wl, resampled[i], 1);
        }
    }
}
