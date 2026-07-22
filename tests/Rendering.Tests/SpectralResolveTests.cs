using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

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
    public void Resolve_D65WhiteAtUnitExposure_MatchesReinhardClosedForm()
    {
        // With tone mapping in the chain, unit exposure no longer maps directly to display
        // white -- that's the whole point of a tone mapper: it decides how much
        // scene-referred luminance any given input represents. D65 white has luminance
        // Y=1, so Reinhard's L/(1+L) scales it to 0.5 before the sRGB matrix/OETF, cross-
        // checked against OetfSrgbChannel's own "0.5 linear -> ~0.7354" reference point.
        var srgb = SpectralResolve.Resolve(D65White, exposure: 1.0, ToneMapOperator.Reinhard);

        Assert.Equal(0.7354, srgb.X, 3);
        Assert.Equal(0.7354, srgb.Y, 3);
        Assert.Equal(0.7354, srgb.Z, 3);
    }

    [Fact]
    public void Resolve_D65WhiteAtHighExposure_SaturatesTowardDisplayWhite()
    {
        // Pushing exposure high enough still saturates toward display white, matching the
        // ACES filmic curve's highlight rolloff (see ToneMappingTests.Aces_SaturatesToExactlyOneForLargeInputs).
        var srgb = SpectralResolve.Resolve(D65White, exposure: 1000.0, ToneMapOperator.Aces);

        Assert.Equal(1.0, srgb.X, 3);
        Assert.Equal(1.0, srgb.Y, 3);
        Assert.Equal(1.0, srgb.Z, 3);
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

    [Fact]
    public void ApplyExposureAndToneMap_DefaultVignetting_MatchesExposureOnlyBehavior()
    {
        var xyz = new CieXyz(2.0, 2.0, 2.0);

        var implicitDefault = SpectralResolve.ApplyExposureAndToneMap(xyz, exposure: 1.5);
        var explicitUnitVignetting = SpectralResolve.ApplyExposureAndToneMap(
            xyz,
            exposure: 1.5,
            ToneMapOperator.Reinhard,
            vignetting: 1.0
        );

        Assert.Equal(implicitDefault, explicitUnitVignetting);
    }

    [Fact]
    public void ApplyExposureAndToneMap_ZeroVignetting_IsZero()
    {
        var result = SpectralResolve.ApplyExposureAndToneMap(
            new CieXyz(5.0, 5.0, 5.0),
            exposure: 1.0,
            ToneMapOperator.Reinhard,
            vignetting: 0.0
        );

        Assert.Equal(CieXyz.Zero, result);
    }

    [Fact]
    public void ApplyExposureAndToneMap_VignettingAndExposureCombineMultiplicatively()
    {
        // Vignetting is a radiometric (pre-tonemap) gain exactly like exposure -- halving
        // one and doubling the other must land on the identical tone-mapped result, since
        // both only ever appear as the product `exposure * vignetting` before the tone map
        // reads luminance.
        var xyz = new CieXyz(3.0, 4.0, 1.0);

        var direct = SpectralResolve.ApplyExposureAndToneMap(
            xyz,
            exposure: 2.0,
            ToneMapOperator.Aces,
            vignetting: 0.5
        );
        var swapped = SpectralResolve.ApplyExposureAndToneMap(
            xyz,
            exposure: 0.5,
            ToneMapOperator.Aces,
            vignetting: 2.0
        );

        Assert.Equal(direct, swapped);
    }

    [Fact]
    public void Resolve_VignettingAppliedBeforeToneMap_DiffersFromPostMultiplyingFinalColor()
    {
        // Regression test for the bug where vignetting was multiplied onto the final
        // tone-mapped/sRGB-encoded color instead of the linear radiometric sample. Tone
        // mapping is nonlinear, so "vignette then tone-map" and "tone-map then vignette"
        // must disagree for a bright, strongly-compressed input.
        var bright = new CieXyz(50.0, 50.0, 50.0);
        const double vignette = 0.3;

        var correct = SpectralResolve.Resolve(
            bright,
            exposure: 1.0,
            ToneMapOperator.Reinhard,
            vignetting: vignette
        );
        var unvignetted = SpectralResolve.Resolve(bright, exposure: 1.0, ToneMapOperator.Reinhard);
        var postMultiplied = unvignetted * (float)vignette;

        Assert.NotEqual(postMultiplied.Y, correct.Y, 3);
    }

    [Fact]
    public void Resolve_ZeroVignetting_ProducesBlack()
    {
        var srgb = SpectralResolve.Resolve(
            D65White,
            exposure: 1.0,
            ToneMapOperator.Reinhard,
            vignetting: 0.0
        );

        Assert.Equal(0f, srgb.X, 6);
        Assert.Equal(0f, srgb.Y, 6);
        Assert.Equal(0f, srgb.Z, 6);
    }

    [Fact]
    public void ApplyExposureAndToneMap_ZeroXyz_IsZero()
    {
        var result = SpectralResolve.ApplyExposureAndToneMap(
            CieXyz.Zero,
            exposure: 1.0,
            ToneMapOperator.Reinhard
        );

        Assert.Equal(CieXyz.Zero, result);
    }

    [Fact]
    public void ApplyExposureAndToneMap_PreservesChromaticity()
    {
        // Luminance-preserving tone mapping scales all three XYZ components by the same
        // ratio, so chromaticity (the color, independent of brightness) must survive HDR
        // compression unchanged even though luminance itself is heavily compressed.
        var hot = new CieXyz(4.0, 5.0, 2.0);

        var toneMapped = SpectralResolve.ApplyExposureAndToneMap(
            hot,
            exposure: 1.0,
            ToneMapOperator.Reinhard
        );

        var (expectedX, expectedY) = hot.Chromaticity;
        var (actualX, actualY) = toneMapped.Chromaticity;

        Assert.Equal(expectedX, actualX, 6);
        Assert.Equal(expectedY, actualY, 6);
        // And luminance must actually have been compressed towards the Reinhard curve.
        Assert.Equal(hot.Y / (1.0 + hot.Y), toneMapped.Y, 9);
    }

    [Fact]
    public void ApplyExposureAndToneMap_AcesSaturatesBrighterInputTowardsWhite()
    {
        var dim = SpectralResolve.ApplyExposureAndToneMap(
            new CieXyz(0.2, 0.2, 0.2),
            exposure: 1.0,
            ToneMapOperator.Aces
        );
        var bright = SpectralResolve.ApplyExposureAndToneMap(
            new CieXyz(100.0, 100.0, 100.0),
            exposure: 1.0,
            ToneMapOperator.Aces
        );

        Assert.True(bright.Y > dim.Y);
        Assert.Equal(1.0, bright.Y, 6);
    }

    [Fact]
    public void Resolve_UsesSelectedToneMapper_ReinhardVsAcesDiffer()
    {
        var xyz = new CieXyz(3.0, 3.0, 3.0);

        var reinhard = SpectralResolve.Resolve(xyz, exposure: 1.0, ToneMapOperator.Reinhard);
        var aces = SpectralResolve.Resolve(xyz, exposure: 1.0, ToneMapOperator.Aces);

        Assert.NotEqual(reinhard, aces);
    }

    [Fact]
    public void Resolve_DefaultToneMapper_MatchesExplicitReinhard()
    {
        var xyz = new CieXyz(0.6, 0.6, 0.6);

        var implicitDefault = SpectralResolve.Resolve(xyz, exposure: 1.0);
        var explicitReinhard = SpectralResolve.Resolve(
            xyz,
            exposure: 1.0,
            ToneMapOperator.Reinhard
        );

        Assert.Equal(implicitDefault, explicitReinhard);
    }
}
