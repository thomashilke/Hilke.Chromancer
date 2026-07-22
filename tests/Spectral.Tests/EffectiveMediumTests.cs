using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class EffectiveMediumTests
{
    private static readonly SpectralRange Range = new(400.0, 700.0, 3);

    [Fact]
    public void Bruggeman_AtVolumeFractionZero_ReducesExactlyToPhase2()
    {
        var phase1 = ComplexIor.Constant(Range, n: 1.0, k: 5.0);
        var phase2 = ComplexIor.Constant(Range, n: 2.5, k: 3.0);

        var mixed = EffectiveMedium.Bruggeman(phase1, phase2, volumeFraction1: 0.0);

        for (var i = 0; i < Range.SampleCount; i++)
        {
            Assert.Equal(phase2[i].Real, mixed[i].Real, 9);
            Assert.Equal(phase2[i].Imaginary, mixed[i].Imaginary, 9);
        }
    }

    [Fact]
    public void Bruggeman_AtVolumeFractionOne_ReducesExactlyToPhase1()
    {
        var phase1 = ComplexIor.Constant(Range, n: 1.0, k: 5.0);
        var phase2 = ComplexIor.Constant(Range, n: 2.5, k: 3.0);

        var mixed = EffectiveMedium.Bruggeman(phase1, phase2, volumeFraction1: 1.0);

        for (var i = 0; i < Range.SampleCount; i++)
        {
            Assert.Equal(phase1[i].Real, mixed[i].Real, 9);
            Assert.Equal(phase1[i].Imaginary, mixed[i].Imaginary, 9);
        }
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(0.9)]
    public void Bruggeman_MixingAPhaseWithItself_IsAFixedPoint(double volumeFraction1)
    {
        // ε1 = ε2 already satisfies the implicit Bruggeman equation for εeff = ε1 at any
        // volume split — a basic self-consistency check of the closed-form root.
        var phase = ComplexIor.Constant(Range, n: 1.8, k: 4.2);

        var mixed = EffectiveMedium.Bruggeman(phase, phase, volumeFraction1);

        for (var i = 0; i < Range.SampleCount; i++)
        {
            Assert.Equal(phase[i].Real, mixed[i].Real, 9);
            Assert.Equal(phase[i].Imaginary, mixed[i].Imaginary, 9);
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.25)]
    [InlineData(0.5)]
    [InlineData(0.75)]
    [InlineData(1.0)]
    public void Bruggeman_OfTwoLossyPhases_StaysPassive(double volumeFraction1)
    {
        // Mixing two absorbing (k > 0) conductor-like phases must never yield a net-gain
        // (k <= 0) medium — Im(ε) >= 0 is the passivity constraint the root selection in
        // SolveBruggeman exists to enforce.
        var phase1 = ComplexIor.Constant(Range, n: 0.5, k: 6.0);
        var phase2 = ComplexIor.Constant(Range, n: 3.0, k: 2.5);

        var mixed = EffectiveMedium.Bruggeman(phase1, phase2, volumeFraction1);

        for (var i = 0; i < Range.SampleCount; i++)
            Assert.True(mixed[i].Imaginary > 0.0);
    }

    [Fact]
    public void Bruggeman_RejectsMismatchedRanges()
    {
        var phase1 = ComplexIor.Constant(Range, n: 1.0, k: 1.0);
        var phase2 = ComplexIor.Constant(new SpectralRange(400.0, 700.0, 5), n: 1.0, k: 1.0);

        Assert.Throws<System.ArgumentException>(() =>
            EffectiveMedium.Bruggeman(phase1, phase2, 0.5)
        );
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void Bruggeman_RejectsVolumeFractionOutsideZeroOne(double volumeFraction1)
    {
        var phase1 = ComplexIor.Constant(Range, n: 1.0, k: 1.0);
        var phase2 = ComplexIor.Constant(Range, n: 2.0, k: 2.0);

        Assert.Throws<System.ArgumentOutOfRangeException>(() =>
            EffectiveMedium.Bruggeman(phase1, phase2, volumeFraction1)
        );
    }
}
