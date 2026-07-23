using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class MeasuredIorPresetsTests
{
    // A single-band SpectralRange centered exactly on wavelengthNm (band center = min +
    // 0.5*width, per SpectralRange.WavelengthAtNm), so Gold(range)[0]/Copper(range)[0] land
    // exactly on the tabulated point — no interpolation — letting the preset be checked
    // against the published Johnson & Christy table directly.
    private static SpectralRange SingleBandAt(double wavelengthNm) =>
        new(wavelengthNm - 0.005, wavelengthNm + 0.005, 1);

    [Theory]
    [InlineData(430.5, 1.45, 1.948)]
    [InlineData(495.9, 1.04, 1.833)]
    [InlineData(616.8, 0.21, 3.272)]
    public void Gold_AtTabulatedWavelength_MatchesJohnsonChristy(
        double wavelengthNm,
        double n,
        double k
    )
    {
        var ior = MeasuredIorPresets.Gold(SingleBandAt(wavelengthNm))[0];

        Assert.Equal(n, ior.Real, 6);
        Assert.Equal(k, ior.Imaginary, 6);
    }

    [Theory]
    [InlineData(430.5, 1.25, 2.305)]
    [InlineData(495.9, 1.22, 2.564)]
    [InlineData(616.8, 0.30, 3.205)]
    public void Copper_AtTabulatedWavelength_MatchesJohnsonChristy(
        double wavelengthNm,
        double n,
        double k
    )
    {
        var ior = MeasuredIorPresets.Copper(SingleBandAt(wavelengthNm))[0];

        Assert.Equal(n, ior.Real, 6);
        Assert.Equal(k, ior.Imaginary, 6);
    }

    [Fact]
    public void Gold_NormalIncidenceReflectance_IsHighInRedLowInBlue_MatchingItsGoldenHue()
    {
        var rRed = Fresnel.Reflectance(1.0, MeasuredIorPresets.Gold(SingleBandAt(616.8))[0], 1.0);
        var rBlue = Fresnel.Reflectance(1.0, MeasuredIorPresets.Gold(SingleBandAt(495.9))[0], 1.0);

        // Closed-form conductor reflectance at normal incidence: R = ((n-1)^2+k^2)/((n+1)^2+k^2),
        // evaluated directly from the published n/k at each wavelength.
        Assert.Equal(0.931, rRed, 3);
        Assert.Equal(0.447, rBlue, 3);
        Assert.True(
            rRed > rBlue,
            "gold should reflect more red than blue light — its defining visual trait"
        );
    }

    [Fact]
    public void Copper_NormalIncidenceReflectance_IsHighInRedLowInBlue_MatchingItsCopperHue()
    {
        var rRed = Fresnel.Reflectance(1.0, MeasuredIorPresets.Copper(SingleBandAt(616.8))[0], 1.0);
        var rBlue = Fresnel.Reflectance(
            1.0,
            MeasuredIorPresets.Copper(SingleBandAt(495.9))[0],
            1.0
        );

        Assert.Equal(0.900, rRed, 3);
        Assert.Equal(0.576, rBlue, 3);
        Assert.True(
            rRed > rBlue,
            "copper should reflect more red than blue light — its defining visual trait"
        );
    }

    [Fact]
    public void Gold_And_Copper_ResampleConsistently_OverTheRendererDefaultRange()
    {
        // Sanity check the presets behave over the renderer's actual default 380-780 nm / 32
        // band grid, not just hand-picked single-band ranges: every band must be a lossy
        // (k > 0) conductor with n, k finite and non-negative.
        var range = SpectralRange.Default;
        var gold = MeasuredIorPresets.Gold(range);
        var copper = MeasuredIorPresets.Copper(range);

        for (var i = 0; i < range.SampleCount; i++)
        {
            Assert.True(gold[i].Real >= 0.0 && double.IsFinite(gold[i].Real));
            Assert.True(gold[i].Imaginary > 0.0 && double.IsFinite(gold[i].Imaginary));
            Assert.True(copper[i].Real >= 0.0 && double.IsFinite(copper[i].Real));
            Assert.True(copper[i].Imaginary > 0.0 && double.IsFinite(copper[i].Imaginary));
        }
    }

    [Theory]
    [InlineData(431.0, 2.19, 3.04)]
    [InlineData(549.0, 3.18, 3.33)]
    [InlineData(704.0, 3.05, 3.39)]
    public void Chromium_AtTabulatedWavelength_MatchesJohnsonChristy(
        double wavelengthNm,
        double n,
        double k
    )
    {
        var ior = MeasuredIorPresets.Chromium(SingleBandAt(wavelengthNm))[0];

        Assert.Equal(n, ior.Real, 6);
        Assert.Equal(k, ior.Imaginary, 6);
    }

    [Theory]
    [InlineData(431.0, 1.71, 2.82)]
    [InlineData(549.0, 1.92, 3.61)]
    [InlineData(704.0, 2.06, 4.50)]
    public void Nickel_AtTabulatedWavelength_MatchesJohnsonChristy(
        double wavelengthNm,
        double n,
        double k
    )
    {
        var ior = MeasuredIorPresets.Nickel(SingleBandAt(wavelengthNm))[0];

        Assert.Equal(n, ior.Real, 6);
        Assert.Equal(k, ior.Imaginary, 6);
    }

    [Theory]
    [InlineData(516.60, 0.87340, 6.2418)]
    [InlineData(619.93, 1.36600, 7.4052)]
    [InlineData(774.91, 2.61540, 8.4914)]
    public void Aluminium_AtTabulatedWavelength_MatchesRakic(
        double wavelengthNm,
        double n,
        double k
    )
    {
        var ior = MeasuredIorPresets.Aluminium(SingleBandAt(wavelengthNm))[0];

        Assert.Equal(n, ior.Real, 6);
        Assert.Equal(k, ior.Imaginary, 6);
    }

    [Fact]
    public void Aluminium_NormalIncidenceReflectance_IsHighAndFairlyFlatAcrossVisible()
    {
        // Real aluminium mirrors reflect ~85-95% fairly uniformly across the visible range --
        // its defining "neutral, very bright" appearance, unlike gold/copper's red-biased hue.
        var range = SpectralRange.Default;
        var ior = MeasuredIorPresets.Aluminium(range);
        for (var i = 0; i < range.SampleCount; i++)
            Assert.InRange(Fresnel.Reflectance(1.0, ior[i], 1.0), 0.85, 0.95);
    }

    [Fact]
    public void Chromium_And_Nickel_ResampleConsistently_OverTheRendererDefaultRange()
    {
        var range = SpectralRange.Default;
        var chromium = MeasuredIorPresets.Chromium(range);
        var nickel = MeasuredIorPresets.Nickel(range);
        for (var i = 0; i < range.SampleCount; i++)
        {
            Assert.True(chromium[i].Real >= 0.0 && double.IsFinite(chromium[i].Real));
            Assert.True(chromium[i].Imaginary > 0.0 && double.IsFinite(chromium[i].Imaginary));
            Assert.True(nickel[i].Real >= 0.0 && double.IsFinite(nickel[i].Real));
            Assert.True(nickel[i].Imaginary > 0.0 && double.IsFinite(nickel[i].Imaginary));
        }
    }

    [Fact]
    public void TungstenCarbide_AtZeroCobalt_ReducesExactlyToTungsten()
    {
        // volumeFraction1 = 0 nullifies the cobalt phase in the Bruggeman mix entirely, so
        // the result must equal elemental tungsten's own measured point (Werner et al.
        // 2009) at a wavelength that's an exact node of tungsten's table.
        var ior = MeasuredIorPresets.TungstenCarbide(
            SingleBandAt(619.921),
            cobaltWeightFraction: 0.0
        )[0];

        Assert.Equal(0.9330, ior.Real, 6);
        Assert.Equal(6.3712, ior.Imaginary, 6);
    }

    [Fact]
    public void TungstenCarbide_AtFullCobalt_ReducesExactlyToCobalt()
    {
        // volumeFraction1 = 1 (cobaltWeightFraction = 1 forces the volume fraction to 1
        // too) nullifies the tungsten phase, so the result must equal elemental cobalt's
        // own measured point (Johnson & Christy 1974) at an exact node of cobalt's table.
        var ior = MeasuredIorPresets.TungstenCarbide(
            SingleBandAt(617.0),
            cobaltWeightFraction: 1.0
        )[0];

        Assert.Equal(2.19, ior.Real, 6);
        Assert.Equal(4.11, ior.Imaginary, 6);
    }

    [Fact]
    public void TungstenCarbide_DefaultGrade_IsPassiveAndHighlyReflectiveAcrossVisible()
    {
        // A WC-10Co cemented carbide is a dense, mostly-tungsten metallic composite:
        // expect strong absorption (k comfortably > 0) and high normal-incidence
        // reflectance everywhere in the visible, in between pure cobalt's (~0.68) and pure
        // tungsten's (~0.92) — bounds set loose enough to tolerate reasonable refinement of
        // the underlying tabulated data, tight enough to catch a broken mix.
        var range = SpectralRange.Default;
        var ior = MeasuredIorPresets.TungstenCarbide(range);

        for (var i = 0; i < range.SampleCount; i++)
        {
            var sample = ior[i];
            Assert.True(double.IsFinite(sample.Real) && sample.Real >= 0.0);
            Assert.True(sample.Imaginary > 1.0);
            Assert.InRange(Fresnel.Reflectance(1.0, sample, 1.0), 0.5, 1.0);
        }
    }

    [Fact]
    public void HighSpeedSteel_AtZeroAlloying_ReducesExactlyToIron()
    {
        var ior = MeasuredIorPresets.HighSpeedSteel(
            SingleBandAt(617.0),
            alloyingWeightFraction: 0.0
        )[0];

        Assert.Equal(2.88, ior.Real, 6);
        Assert.Equal(3.05, ior.Imaginary, 6);
    }

    [Fact]
    public void HighSpeedSteel_AtFullAlloying_ReducesExactlyToTungsten()
    {
        var ior = MeasuredIorPresets.HighSpeedSteel(
            SingleBandAt(619.921),
            alloyingWeightFraction: 1.0
        )[0];

        Assert.Equal(0.9330, ior.Real, 6);
        Assert.Equal(6.3712, ior.Imaginary, 6);
    }

    [Fact]
    public void HighSpeedSteel_DefaultGrade_IsPassiveAndModeratelyReflectiveAcrossVisible()
    {
        // An M2-grade HSS is mostly iron with a modest tungsten-like carbide fraction:
        // reflectance should sit above pure iron's (~0.53) but stay well below pure
        // tungsten's (~0.92) — the grayish, less mirror-like look real tool steel has.
        var range = SpectralRange.Default;
        var ior = MeasuredIorPresets.HighSpeedSteel(range);

        for (var i = 0; i < range.SampleCount; i++)
        {
            var sample = ior[i];
            Assert.True(double.IsFinite(sample.Real) && sample.Real >= 0.0);
            Assert.True(sample.Imaginary > 1.0);
            Assert.InRange(Fresnel.Reflectance(1.0, sample, 1.0), 0.3, 0.8);
        }
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void TungstenCarbide_RejectsCobaltWeightFractionOutsideZeroOne(
        double cobaltWeightFraction
    )
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() =>
            MeasuredIorPresets.TungstenCarbide(SpectralRange.Default, cobaltWeightFraction)
        );
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void HighSpeedSteel_RejectsAlloyingWeightFractionOutsideZeroOne(
        double alloyingWeightFraction
    )
    {
        Assert.Throws<System.ArgumentOutOfRangeException>(() =>
            MeasuredIorPresets.HighSpeedSteel(SpectralRange.Default, alloyingWeightFraction)
        );
    }
}
