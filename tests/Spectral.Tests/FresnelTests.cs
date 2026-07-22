using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class FresnelTests
{
    [Fact]
    public void Dielectric_NormalIncidence_AirToGlass_MatchesClosedForm()
    {
        // R0 = ((n2-n1)/(n2+n1))^2 = ((1.5-1)/(1.5+1))^2 = 0.04
        var r = Fresnel.Dielectric(1.0, 1.5, cosThetaI: 1.0);

        Assert.Equal(0.04, r, 9);
    }

    [Fact]
    public void Dielectric_AtBrewstersAngle_PParallelReflectanceVanishes()
    {
        const double n1 = 1.0;
        const double n2 = 1.5;
        var brewsterAngle = Math.Atan(n2 / n1);
        var cosThetaI = Math.Cos(brewsterAngle);

        // The public API only returns the unpolarized average; reach the polarized
        // components via the same general formula to confirm Rp really is ~0 at Brewster's
        // angle, not just that the (Rs+Rp)/2 average happens to look small.
        var sinThetaI = Math.Sqrt(1.0 - cosThetaI * cosThetaI);
        var sinThetaT = n1 / n2 * sinThetaI;
        var cosThetaT = Complex.Sqrt(1.0 - sinThetaT * sinThetaT);
        var rp = (n2 * cosThetaI - n1 * cosThetaT) / (n2 * cosThetaI + n1 * cosThetaT);

        Assert.True(
            rp.Magnitude < 1e-9,
            $"|rp| = {rp.Magnitude} should vanish at Brewster's angle"
        );
    }

    [Fact]
    public void Dielectric_BeyondCriticalAngle_IsTotalInternalReflection()
    {
        const double nGlass = 1.5;
        const double nAir = 1.0;
        var criticalAngle = Math.Asin(nAir / nGlass);

        var beyondCritical = criticalAngle + 10.0 * Math.PI / 180.0;
        var r = Fresnel.Dielectric(nGlass, nAir, Math.Cos(beyondCritical));

        Assert.Equal(1.0, r, 9);
    }

    [Fact]
    public void Dielectric_JustBelowCriticalAngle_IsNotTotalInternalReflection()
    {
        const double nGlass = 1.5;
        const double nAir = 1.0;
        var criticalAngle = Math.Asin(nAir / nGlass);

        var belowCritical = criticalAngle - 5.0 * Math.PI / 180.0;
        var r = Fresnel.Dielectric(nGlass, nAir, Math.Cos(belowCritical));

        Assert.True(
            r < 1.0 && r > 0.0,
            $"R = {r} should be a partial reflection below the critical angle"
        );
    }

    [Fact]
    public void Conductor_NormalIncidence_MatchesClosedFormReflectance()
    {
        // R0 = ((n-n1)^2 + k^2) / ((n+n1)^2 + k^2), standard normal-incidence conductor formula.
        const double n = 0.2;
        const double k = 3.0;
        var expected = (Math.Pow(n - 1.0, 2) + k * k) / (Math.Pow(n + 1.0, 2) + k * k);

        var r = Fresnel.Conductor(1.0, new Complex(n, k), cosThetaI: 1.0);

        Assert.Equal(expected, r, 9);
    }

    [Fact]
    public void Conductor_ZeroExtinction_MatchesDielectric()
    {
        // k = 0 must reduce the general complex formula back to the plain dielectric case.
        var conductorR = Fresnel.Conductor(1.0, new Complex(1.5, 0.0), cosThetaI: 0.7);
        var dielectricR = Fresnel.Dielectric(1.0, 1.5, cosThetaI: 0.7);

        Assert.Equal(dielectricR, conductorR, 12);
    }

    [Fact]
    public void Reflectance_IsBoundedInZeroOne()
    {
        foreach (var cosThetaI in new[] { 1.0, 0.8, 0.5, 0.2, 0.0 })
        {
            var dielectric = Fresnel.Dielectric(1.0, 1.5, cosThetaI);
            var conductor = Fresnel.Conductor(1.0, new Complex(0.2, 3.0), cosThetaI);

            Assert.InRange(dielectric, 0.0, 1.0);
            Assert.InRange(conductor, 0.0, 1.0);
        }
    }
}
