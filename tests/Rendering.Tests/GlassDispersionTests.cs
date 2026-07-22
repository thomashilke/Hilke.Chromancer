using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class GlassDispersionTests
{
    [Fact]
    public void SellmeierNBk7_IndexD_MatchesPublishedNd()
    {
        // Schott N-BK7 datasheet: nd = 1.5168 at the d-line (587.5618 nm).
        var nd = SellmeierGlass.NBk7.IndexD();

        Assert.Equal(1.5168, nd, 4);
    }

    [Fact]
    public void SellmeierNBk7_AbbeNumber_MatchesPublishedVd()
    {
        // Schott N-BK7 datasheet: Vd = 64.17.
        var vd = SellmeierGlass.NBk7.AbbeNumber();

        Assert.Equal(64.17, vd, 1);
    }

    [Fact]
    public void SellmeierNBk7_IndexIncreasesTowardShorterWavelengths()
    {
        // Normal dispersion: n(blue) > n(red) for ordinary optical glass across the
        // visible band.
        var nBlue = SellmeierGlass.NBk7.IndexAt(FraunhoferLines.FLineNm);
        var nRed = SellmeierGlass.NBk7.IndexAt(FraunhoferLines.CLineNm);

        Assert.True(nBlue > nRed);
    }

    [Fact]
    public void SellmeierSf11_IsMoreDispersiveThanNBk7()
    {
        // SF11 is a dense flint glass, much more dispersive (lower Abbe number) than the
        // N-BK7 crown glass it's commonly paired with in achromatic doublets.
        var vdSf11 = SellmeierGlass.Sf11.AbbeNumber();
        var vdNBk7 = SellmeierGlass.NBk7.AbbeNumber();

        Assert.True(vdSf11 < vdNBk7);
    }

    [Fact]
    public void CauchyFromNdAbbe_ReproducesInputNdAndAbbeNumber()
    {
        // The whole point of the nd/Abbe-number fallback: given only a datasheet's single
        // nd/Vd pair (no fitted Sellmeier coefficients), the resulting Cauchy curve must
        // reproduce that exact nd/Vd pair at the d/F/C lines it was fit against.
        var glass = CauchyGlass.FromNdAbbe(nd: 1.5168, abbeNumberVd: 64.17);

        Assert.Equal(1.5168, glass.IndexD(), 4);
        Assert.Equal(64.17, glass.AbbeNumber(), 1);
    }

    [Fact]
    public void CauchyFromNBk7NdAbbe_ApproximatesSellmeierAcrossVisibleBand()
    {
        // The Cauchy fallback is deliberately less accurate away from the fit points, but
        // it should still track the "real" Sellmeier curve closely across the visible band.
        var sellmeier = SellmeierGlass.NBk7;
        var cauchy = CauchyGlass.FromNdAbbe(sellmeier.IndexD(), sellmeier.AbbeNumber());

        for (var wavelengthNm = 400.0; wavelengthNm <= 700.0; wavelengthNm += 25.0)
        {
            var expected = sellmeier.IndexAt(wavelengthNm);
            var actual = cauchy.IndexAt(wavelengthNm);
            Assert.Equal(expected, actual, 2);
        }
    }

    [Fact]
    public void ToSpectralDistribution_SamplesIndexAtEachBandCenter()
    {
        var range = SpectralRange.Default;
        var distribution = SellmeierGlass.NBk7.ToSpectralDistribution(range);

        Assert.Equal(range.SampleCount, distribution.Count);
        for (var i = 0; i < range.SampleCount; i++)
        {
            var wavelengthNm = range.WavelengthAtNm(i);
            Assert.Equal(SellmeierGlass.NBk7.IndexAt(wavelengthNm), distribution[i], 9);
        }
    }
}
