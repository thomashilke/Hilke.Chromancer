using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class CieObserverTests
{
    // Published CIE D65 white point (ISO/CIE 11664-2:2022 / IEC 61966-2-1).
    private const double D65WhitePointX = 0.3127;
    private const double D65WhitePointY = 0.3290;

    [Fact]
    public void D65_NativeResolution_IntegratesToPublishedWhitePoint()
    {
        var cmf = CieObserver.Native;
        var d65 = StandardIlluminants.D65Native;

        var xyz = cmf.Integrate(d65);
        var (x, y) = xyz.Chromaticity;

        Assert.Equal(D65WhitePointX, x, 3);
        Assert.Equal(D65WhitePointY, y, 3);
    }

    [Fact]
    public void D65_ResampledToRendererDefault_StillMatchesWhitePointApproximately()
    {
        // Exercises the actual code path the renderer will use: CMFs and the illuminant
        // resampled down to the default 32-band shading resolution, not the 81-sample
        // reference table.
        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var d65 = StandardIlluminants.D65(range);

        var xyz = cmf.Integrate(d65);
        var (x, y) = xyz.Chromaticity;

        // Coarser sampling introduces more quadrature error, so allow a looser tolerance.
        Assert.Equal(D65WhitePointX, x, 2);
        Assert.Equal(D65WhitePointY, y, 2);
    }

    [Fact]
    public void Resample_PreservesTotalLuminanceIntegralApproximately()
    {
        var native = CieObserver.Native.YBar;
        var coarse = native.Resample(SpectralRange.Default);

        // Resampling is linear interpolation, not re-quadrature, so the integrals should
        // agree closely but not bit-exactly.
        var relativeError =
            System.Math.Abs(native.Integrate() - coarse.Integrate()) / native.Integrate();
        Assert.True(relativeError < 0.02, $"relative error {relativeError} too large");
    }
}
