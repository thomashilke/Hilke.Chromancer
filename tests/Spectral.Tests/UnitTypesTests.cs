using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class UnitTypesTests
{
    private static readonly SpectralRange Range = new(400.0, 700.0, 3); // bands at 450, 550, 650

    [Fact]
    public void Radiance_Arithmetic_IsElementwiseOnUnderlyingDistribution()
    {
        var a = new Radiance(SpectralDistribution.Constant(Range, 1.0));
        var b = new Radiance(SpectralDistribution.Constant(Range, 2.0));

        var sum = a + b;
        var scaled = a * 4.0;

        for (var i = 0; i < Range.SampleCount; i++)
        {
            Assert.Equal(3.0, sum.Value[i], 9);
            Assert.Equal(4.0, scaled.Value[i], 9);
        }
    }

    [Fact]
    public void Irradiance_ToRadiantFlux_IntegratesOverAreaAndWavelength()
    {
        // Constant 2 W/m^2/nm over a 300nm-wide band, on a 1 m^2 patch -> 600 W.
        var irradiance = new Irradiance(SpectralDistribution.Constant(Range, 2.0));

        var flux = irradiance.ToRadiantFlux(areaM2: 1.0);

        Assert.Equal(600.0, flux.Watts, 9);
    }

    [Fact]
    public void RadiantFlux_FromSpectralFluxDensity_MatchesDirectIntegration()
    {
        var density = SpectralDistribution.FromFunction(Range, wl => wl / 100.0);

        var flux = RadiantFlux.FromSpectralFluxDensity(density);

        Assert.Equal(density.Integrate(), flux.Watts, 9);
    }

    [Fact]
    public void Radiance_ToCieXyz_MatchesDirectColorMatchingFunctionIntegration()
    {
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var radiance = new Radiance(StandardIlluminants.D65(range));

        var viaRadiance = radiance.ToCieXyz(cmf);
        var viaCmf = cmf.Integrate(radiance.Value);

        Assert.Equal(viaCmf.X, viaRadiance.X, 9);
        Assert.Equal(viaCmf.Y, viaRadiance.Y, 9);
        Assert.Equal(viaCmf.Z, viaRadiance.Z, 9);
    }

    [Fact]
    public void ComplexIor_FromConstant_MatchesDielectricAndConstantFactories()
    {
        var range = new SpectralRange(400.0, 700.0, 4);
        var dielectric = ComplexIor.Dielectric(range, 1.5);
        var conductor = ComplexIor.Constant(range, 0.2, 3.0);

        for (var i = 0; i < range.SampleCount; i++)
        {
            Assert.Equal(new Complex(1.5, 0.0), dielectric[i]);
            Assert.Equal(new Complex(0.2, 3.0), conductor[i]);
        }
    }

    [Fact]
    public void ComplexIor_FromDistributions_TracksPerBandValues()
    {
        var range = new SpectralRange(400.0, 700.0, 3);
        var n = SpectralDistribution.FromFunction(range, wl => wl / 300.0);
        var k = SpectralDistribution.Constant(range, 1.0);

        var ior = new ComplexIor(n, k);

        for (var i = 0; i < range.SampleCount; i++)
            Assert.Equal(new Complex(n[i], 1.0), ior[i]);
    }

    [Fact]
    public void Fresnel_Spectral_MatchesPerBandScalarReflectance()
    {
        var range = new SpectralRange(400.0, 700.0, 4);
        var ior = ComplexIor.Constant(range, 0.2, 3.0);

        var spectral = Fresnel.Spectral(1.0, ior, cosThetaI: 0.6);

        for (var i = 0; i < range.SampleCount; i++)
        {
            var expected = Fresnel.Conductor(1.0, ior[i], 0.6);
            Assert.Equal(expected, spectral[i], 12);
        }
    }
}
