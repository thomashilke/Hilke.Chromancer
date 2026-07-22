using System;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class ClearSkyAtmosphereTests
{
    private static int NearestBandIndex(SpectralRange range, double wavelengthNm)
    {
        var best = 0;
        var bestDelta = double.MaxValue;
        for (var i = 0; i < range.SampleCount; i++)
        {
            var delta = Math.Abs(range.WavelengthAtNm(i) - wavelengthNm);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = i;
            }
        }
        return best;
    }

    [Fact]
    public void Transmittance_AtZenith_MatchesClosedFormOpticalDepth()
    {
        var range = SpectralRange.Default;
        var atmosphere = new ClearSkyAtmosphere(range);
        var band = NearestBandIndex(range, 550.0);
        var wavelengthNm = range.WavelengthAtNm(band);

        var rayleighTau =
            AtmosphereMedium.RayleighCoefficientM1(wavelengthNm)
            * AtmosphereMedium.RayleighScaleHeightM;
        var mieTau = AtmosphereMedium.MieExtinctionCoefficientM1 * AtmosphereMedium.MieScaleHeightM;
        // The ozone tent density profile integrates to an effective column of 15km
        // (0.5 * (40km - 10km) * peak density 1.0).
        var ozoneCrossSection = EarthAtmosphereSpectra.OzoneCrossSection(range)[band];
        var ozoneTau = ozoneCrossSection * AtmosphereMedium.OzoneMaxNumberDensityM3 * 15000.0;

        var expected = Math.Exp(-(rayleighTau + mieTau + ozoneTau));
        var actual = atmosphere.Transmittance(0.0, 1.0)[band];

        var relativeError = Math.Abs(actual - expected) / expected;
        Assert.True(
            relativeError < 0.02,
            $"expected {expected}, got {actual}, relative error {relativeError}"
        );
    }

    [Fact]
    public void Transmittance_IsBoundedAndApproachesOneAtTopOfAtmosphere()
    {
        var range = SpectralRange.Default;
        var atmosphere = new ClearSkyAtmosphere(range);
        var topHeightM = AtmosphereMedium.TopRadiusM - AtmosphereMedium.BottomRadiusM;

        foreach (var heightM in new[] { 0.0, 2000.0, 20000.0, topHeightM })
        foreach (var cosZenith in new[] { -1.0, -0.5, 0.0, 0.5, 1.0 })
        {
            var transmittance = atmosphere.Transmittance(heightM, cosZenith);
            for (var band = 0; band < range.SampleCount; band++)
            {
                Assert.True(transmittance[band] > 0.0, "transmittance must be strictly positive");
                Assert.True(transmittance[band] <= 1.0 + 1e-9, "transmittance must not exceed 1");
            }
        }

        var atTop = atmosphere.Transmittance(topHeightM, 1.0);
        for (var band = 0; band < range.SampleCount; band++)
            Assert.True(
                atTop[band] > 0.99,
                $"band {band}: {atTop[band]} should be ~1 at top of atmosphere"
            );
    }

    [Fact]
    public void DirectSunIrradiance_NeverExceedsExtraterrestrialIrradiance_AndDecreasesTowardHorizon()
    {
        var range = SpectralRange.Default;
        var atmosphere = new ClearSkyAtmosphere(range);
        var solar = ClearSkyAtmosphere.SolarIrradiance(range);

        var atZenith = atmosphere.DirectSunIrradiance(0.0, 1.0);
        var atMidSky = atmosphere.DirectSunIrradiance(0.0, 0.5);
        var nearHorizon = atmosphere.DirectSunIrradiance(0.0, 0.05);

        for (var band = 0; band < range.SampleCount; band++)
        {
            Assert.True(atZenith[band] <= solar[band] + 1e-12);
            Assert.True(atMidSky[band] <= solar[band] + 1e-12);
            Assert.True(nearHorizon[band] <= solar[band] + 1e-12);

            Assert.True(
                atZenith[band] > atMidSky[band],
                $"band {band}: irradiance should decrease as the sun approaches the horizon"
            );
            Assert.True(
                atMidSky[band] > nearHorizon[band],
                $"band {band}: irradiance should decrease as the sun approaches the horizon"
            );
        }
    }

    [Fact]
    public void SkyRadiance_LookingStraightUpWithHighSun_IsBluerThanRed()
    {
        var range = SpectralRange.Default;
        var atmosphere = new ClearSkyAtmosphere(range);
        var solar = ClearSkyAtmosphere.SolarIrradiance(range);
        var blueBand = NearestBandIndex(range, 440.0);
        var redBand = NearestBandIndex(range, 650.0);

        var radiance = atmosphere.SkyRadiance(
            heightM: 0.0,
            viewCosZenith: 1.0,
            sunRelativeAzimuthCos: 1.0,
            sunCosZenith: 0.9,
            extraterrestrialSolarIrradiance: solar
        );

        Assert.True(
            radiance.Value[blueBand] > radiance.Value[redBand],
            $"blue({radiance.Value[blueBand]}) should exceed red({radiance.Value[redBand]}) for Rayleigh-dominated zenith sky"
        );
    }

    [Fact]
    public void SkyRadiance_NearHorizon_IsLessBlueThanStraightUp()
    {
        var range = SpectralRange.Default;
        var atmosphere = new ClearSkyAtmosphere(range);
        var solar = ClearSkyAtmosphere.SolarIrradiance(range);
        var blueBand = NearestBandIndex(range, 440.0);
        var redBand = NearestBandIndex(range, 650.0);
        const double sunCosZenith = 0.3; // low sun

        var straightUp = atmosphere.SkyRadiance(
            heightM: 2.0,
            viewCosZenith: 1.0,
            sunRelativeAzimuthCos: 1.0,
            sunCosZenith: sunCosZenith,
            extraterrestrialSolarIrradiance: solar
        );
        var nearHorizon = atmosphere.SkyRadiance(
            heightM: 2.0,
            viewCosZenith: 0.05,
            sunRelativeAzimuthCos: 1.0,
            sunCosZenith: sunCosZenith,
            extraterrestrialSolarIrradiance: solar
        );

        var straightUpRatio = straightUp.Value[blueBand] / straightUp.Value[redBand];
        var horizonRatio = nearHorizon.Value[blueBand] / nearHorizon.Value[redBand];

        Assert.True(
            horizonRatio < straightUpRatio,
            $"horizon blue/red ratio ({horizonRatio}) should be smaller than zenith's ({straightUpRatio})"
        );
    }

    [Fact]
    public void SkyRadiance_GroundHitWithHigherAlbedo_IsBrighterOrEqual()
    {
        var range = SpectralRange.Default;
        var darkGround = new ClearSkyAtmosphere(range, SpectralDistribution.Constant(range, 0.0));
        var brightGround = new ClearSkyAtmosphere(range, SpectralDistribution.Constant(range, 0.8));
        var solar = ClearSkyAtmosphere.SolarIrradiance(range);

        var darkRadiance = darkGround.SkyRadiance(
            heightM: 2.0,
            viewCosZenith: -0.3, // ray points below the local horizon -> hits the ground
            sunRelativeAzimuthCos: 1.0,
            sunCosZenith: 0.9,
            extraterrestrialSolarIrradiance: solar
        );
        var brightRadiance = brightGround.SkyRadiance(
            heightM: 2.0,
            viewCosZenith: -0.3,
            sunRelativeAzimuthCos: 1.0,
            sunCosZenith: 0.9,
            extraterrestrialSolarIrradiance: solar
        );

        for (var band = 0; band < range.SampleCount; band++)
        {
            Assert.True(
                brightRadiance.Value[band] >= darkRadiance.Value[band] - 1e-15,
                $"band {band}: higher ground albedo should not decrease sky radiance"
            );
        }
    }

    [Fact]
    public void SkyRadiance_IsFiniteAndNonNegative_AcrossAWideAngleGrid()
    {
        // Indirect check that the multiple-scattering geometric-series extrapolation
        // (L2/(1-f_ms)) never diverges or produces negative energy across the model's
        // domain -- MultipleScatteringLut is internal, so this exercises it only through
        // the public SkyRadiance surface.
        var range = new SpectralRange(380.0, 780.0, 8); // small range: fast LUT bake for this check
        var atmosphere = new ClearSkyAtmosphere(range);
        var solar = ClearSkyAtmosphere.SolarIrradiance(range);

        foreach (var heightM in new[] { 0.0, 500.0, 5000.0 })
        foreach (var viewCosZenith in new[] { -0.8, -0.2, 0.2, 0.6, 1.0 })
        foreach (var sunCosZenith in new[] { -0.5, 0.1, 0.5, 1.0 })
        {
            var radiance = atmosphere.SkyRadiance(
                heightM,
                viewCosZenith,
                sunRelativeAzimuthCos: 1.0,
                sunCosZenith,
                extraterrestrialSolarIrradiance: solar
            );
            for (var band = 0; band < range.SampleCount; band++)
            {
                Assert.True(
                    double.IsFinite(radiance.Value[band]),
                    $"h={heightM} vz={viewCosZenith} sz={sunCosZenith} band={band}: non-finite radiance"
                );
                Assert.True(
                    radiance.Value[band] >= 0.0,
                    $"h={heightM} vz={viewCosZenith} sz={sunCosZenith} band={band}: negative radiance"
                );
            }
        }
    }
}
