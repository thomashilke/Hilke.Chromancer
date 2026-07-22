using System;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class BlackbodyTests
{
    [Theory]
    [InlineData(5778.0)] // Sun-like
    [InlineData(2700.0)] // incandescent bulb
    [InlineData(10000.0)] // hot blue star
    public void PeakWavelength_MatchesWiensDisplacementLaw(double temperatureK)
    {
        var predictedNm = Blackbody.PeakWavelengthNm(temperatureK);

        // Numerically search for the argmax of SpectralRadiance at 1nm resolution around
        // the predicted peak, independent of the closed-form Wien's law formula itself.
        var searchLo = (int)Math.Max(1.0, predictedNm - 500.0);
        var searchHi = (int)(predictedNm + 500.0);

        var bestNm = searchLo;
        var bestValue = Blackbody.SpectralRadiance(searchLo, temperatureK);
        for (var nm = searchLo + 1; nm <= searchHi; nm++)
        {
            var value = Blackbody.SpectralRadiance(nm, temperatureK);
            if (value > bestValue)
            {
                bestValue = value;
                bestNm = nm;
            }
        }

        Assert.True(
            Math.Abs(bestNm - predictedNm) <= 2.0,
            $"numeric peak {bestNm}nm vs Wien's law prediction {predictedNm}nm"
        );
    }

    [Theory]
    [InlineData(3000.0)]
    [InlineData(5778.0)]
    [InlineData(9000.0)]
    public void SpectralExitance_NumericallyIntegratesToStefanBoltzmannLaw(double temperatureK)
    {
        // Independently cross-checks the per-wavelength Planck's law implementation
        // against the closed-form Stefan-Boltzmann total exitance, via a wide-range
        // trapezoidal integration (not the renderer's 380-780nm visible-range machinery).
        const double loNm = 10.0;
        const double hiNm = 200_000.0;
        const int steps = 200_000;
        var stepNm = (hiNm - loNm) / steps;

        var total = 0.0;
        var prev = Blackbody.SpectralExitance(loNm, temperatureK);
        for (var i = 1; i <= steps; i++)
        {
            var wl = loNm + i * stepNm;
            var cur = Blackbody.SpectralExitance(wl, temperatureK);
            total += 0.5 * (prev + cur) * stepNm;
            prev = cur;
        }

        var expected = Blackbody.TotalExitance(temperatureK);
        var relativeError = Math.Abs(total - expected) / expected;

        Assert.True(relativeError < 1e-3, $"relative error {relativeError} too large");
    }

    [Fact]
    public void StefanBoltzmannConstant_MatchesKnownValue()
    {
        // CODATA value, derived here from h, c, k_B rather than hardcoded directly.
        Assert.Equal(5.670374419e-8, Blackbody.StefanBoltzmannConstant, 12);
    }

    [Fact]
    public void ToRadiance_SamplesMatchScalarSpectralRadiance()
    {
        var range = new SpectralRange(400.0, 700.0, 6);
        var radiance = Blackbody.ToRadiance(range, 5778.0);

        for (var i = 0; i < range.SampleCount; i++)
        {
            var wl = range.WavelengthAtNm(i);
            Assert.Equal(Blackbody.SpectralRadiance(wl, 5778.0), radiance.Value[i], 15);
        }
    }
}
