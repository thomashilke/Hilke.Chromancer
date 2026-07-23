using Hilke.Chromancer.BrdfBench;
using Xunit;

namespace Hilke.Chromancer.BrdfBench.Tests;

public class RmseAccumulatorTests
{
    [Fact]
    public void Rmse_IsZero_WhenAllResidualsAreZero()
    {
        var acc = new RmseAccumulator();
        acc.Add(0.0);
        acc.Add(0.0);
        acc.Add(0.0);

        Assert.Equal(0.0, acc.Rmse);
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(-2.25)]
    public void Rmse_MatchesKnownClosedForm_ForConstantResidual(double k)
    {
        var acc = new RmseAccumulator();
        for (var i = 0; i < 10; i++)
            acc.Add(k);

        // sqrt(mean(k^2)) == |k| when every residual is the same constant k.
        Assert.Equal(System.Math.Abs(k), acc.Rmse, 12);
    }

    [Fact]
    public void Rmse_IsNaN_WhenNoResidualsAdded()
    {
        var acc = new RmseAccumulator();

        Assert.True(double.IsNaN(acc.Rmse));
    }
}
