using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class ToneMappingTests
{
    [Fact]
    public void Reinhard_Zero_IsZero()
    {
        Assert.Equal(0.0, ToneMapping.Reinhard(0.0));
    }

    [Theory]
    [InlineData(1.0, 0.5)]
    [InlineData(3.0, 0.75)]
    [InlineData(9.0, 0.9)]
    public void Reinhard_MatchesClosedFormLd_LOver1PlusL(double luminance, double expected)
    {
        // L_d = L / (1 + L) -- the defining closed-form of the classic Reinhard operator,
        // reproducible by hand for any input.
        Assert.Equal(expected, ToneMapping.Reinhard(luminance), 9);
    }

    [Fact]
    public void Reinhard_NeverReachesOne()
    {
        Assert.True(ToneMapping.Reinhard(1_000_000.0) < 1.0);
    }

    [Fact]
    public void Reinhard_IsMonotonicallyIncreasing()
    {
        var low = ToneMapping.Reinhard(0.2);
        var high = ToneMapping.Reinhard(5.0);

        Assert.True(high > low);
    }

    [Fact]
    public void Aces_Zero_IsZero()
    {
        Assert.Equal(0.0, ToneMapping.Aces(0.0));
    }

    [Fact]
    public void Aces_UnitLuminance_MatchesNarkowiczReferenceValue()
    {
        // Narkowicz's published ACES filmic fit at x=1: (1*(2.51+0.03))/(1*(2.43+0.59)+0.14)
        // = 2.54/3.16 ~ 0.80380.
        Assert.Equal(0.80380, ToneMapping.Aces(1.0), 4);
    }

    [Fact]
    public void Aces_SaturatesToExactlyOneForLargeInputs()
    {
        // Unlike Reinhard, the ACES fit's asymptote exceeds 1 and must be clamped -- the
        // filmic highlight rolloff actually reaches display white for a bright enough input.
        Assert.Equal(1.0, ToneMapping.Aces(1000.0));
    }

    [Fact]
    public void Aces_IsMonotonicallyIncreasingBelowSaturation()
    {
        var low = ToneMapping.Aces(0.2);
        var mid = ToneMapping.Aces(1.0);
        var high = ToneMapping.Aces(3.0);

        Assert.True(mid > low);
        Assert.True(high > mid);
    }

    [Fact]
    public void Apply_DispatchesToTheSelectedOperator()
    {
        Assert.Equal(ToneMapping.Reinhard(2.0), ToneMapping.Apply(2.0, ToneMapOperator.Reinhard));
        Assert.Equal(ToneMapping.Aces(2.0), ToneMapping.Apply(2.0, ToneMapOperator.Aces));
    }
}
