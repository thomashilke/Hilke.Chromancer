using Rendering;
using Spectral;
using Xunit;

namespace Rendering.Tests;

public class SpectralResolveTests
{
    // CIE standard illuminant D65 white point in XYZ (Y normalized to 1), the reference
    // white the sRGB primaries matrix (IEC 61966-2-1) is defined against.
    private static readonly CieXyz D65White = new(0.9505, 1.0, 1.089);

    [Fact]
    public void LinearSrgbFromXyz_D65White_MapsToApproximatelyWhite()
    {
        // Defining property of the sRGB primaries matrix: the D65 white point in XYZ must
        // map to (1, 1, 1) in linear sRGB.
        var linear = SpectralResolve.LinearSrgbFromXyz(D65White);

        Assert.Equal(1.0, linear.X, 2);
        Assert.Equal(1.0, linear.Y, 2);
        Assert.Equal(1.0, linear.Z, 2);
    }

    [Fact]
    public void LinearSrgbFromXyz_Zero_IsZero()
    {
        var linear = SpectralResolve.LinearSrgbFromXyz(CieXyz.Zero);

        Assert.Equal(0.0, linear.X, 6);
        Assert.Equal(0.0, linear.Y, 6);
        Assert.Equal(0.0, linear.Z, 6);
    }

    [Fact]
    public void OetfSrgbChannel_Zero_IsZero()
    {
        Assert.Equal(0f, SpectralResolve.OetfSrgbChannel(0f));
    }

    [Fact]
    public void OetfSrgbChannel_One_IsOne()
    {
        Assert.Equal(1f, SpectralResolve.OetfSrgbChannel(1f), 5);
    }

    [Fact]
    public void OetfSrgbChannel_BelowLinearSegmentThreshold_UsesLinearSegment()
    {
        // Below 0.0031308 the sRGB OETF is exactly 12.92 * linear (no gamma curve).
        const float linear = 0.001f;

        Assert.Equal(12.92f * linear, SpectralResolve.OetfSrgbChannel(linear), 6);
    }

    [Fact]
    public void OetfSrgbChannel_MidGray_MatchesKnownReference()
    {
        // 0.5 linear -> ~0.735 sRGB is the standard textbook reference point for this OETF.
        Assert.Equal(0.7354, SpectralResolve.OetfSrgbChannel(0.5f), 3);
    }

    [Fact]
    public void OetfSrgbChannel_ClampsOutOfRangeInput()
    {
        Assert.Equal(1f, SpectralResolve.OetfSrgbChannel(2f), 5);
        Assert.Equal(0f, SpectralResolve.OetfSrgbChannel(-1f), 5);
    }

    [Fact]
    public void Resolve_D65WhiteAtUnitExposure_MapsToDisplayWhite()
    {
        var srgb = SpectralResolve.Resolve(D65White, exposure: 1.0);

        Assert.Equal(1.0, srgb.X, 2);
        Assert.Equal(1.0, srgb.Y, 2);
        Assert.Equal(1.0, srgb.Z, 2);
    }

    [Fact]
    public void Resolve_ExposureScalesBrightnessBeforeTonemapping()
    {
        // Halving exposure on an over-bright input should still land strictly darker than
        // full exposure once both pass through the OETF (monotonic below the clip).
        var full = SpectralResolve.Resolve(D65White, exposure: 0.5);
        var half = SpectralResolve.Resolve(D65White, exposure: 0.25);

        Assert.True(half.Y < full.Y);
    }
}
