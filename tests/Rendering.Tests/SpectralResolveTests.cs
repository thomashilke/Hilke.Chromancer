using System;
using System.Numerics;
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

    [Fact]
    public void ApplySensorNoise_ZeroAmount_IsNoOp()
    {
        var exposed = new CieXyz(2.0, 3.0, 1.0);

        var result = SpectralResolve.ApplySensorNoise(
            exposed,
            sensorNoiseAmount: 0.0,
            standardNormalSample: 5.0
        );

        Assert.Equal(exposed, result);
    }

    [Fact]
    public void ApplySensorNoise_ZeroLuminance_IsNoOp()
    {
        var result = SpectralResolve.ApplySensorNoise(
            CieXyz.Zero,
            sensorNoiseAmount: 0.5,
            standardNormalSample: 3.0
        );

        Assert.Equal(CieXyz.Zero, result);
    }

    [Fact]
    public void ApplySensorNoise_PositiveSample_IncreasesLuminanceBySigmaTimesSample()
    {
        // sigma = amount * sqrt(Y); with a +1 standard-normal draw the noisy luminance
        // must land exactly one sigma above the noiseless value -- the defining property
        // of the additive-Gaussian shot-noise model.
        var exposed = new CieXyz(4.0, 4.0, 4.0);
        const double amount = 0.1;
        var sigma = amount * Math.Sqrt(exposed.Y);

        var result = SpectralResolve.ApplySensorNoise(exposed, amount, standardNormalSample: 1.0);

        Assert.Equal(exposed.Y + sigma, result.Y, 9);
    }

    [Fact]
    public void ApplySensorNoise_LargeNegativeSample_ClampsLuminanceToZero()
    {
        // A real photon count can never go negative -- a large enough negative draw must
        // clamp at zero rather than producing negative luminance.
        var exposed = new CieXyz(1.0, 1.0, 1.0);

        var result = SpectralResolve.ApplySensorNoise(
            exposed,
            sensorNoiseAmount: 0.5,
            standardNormalSample: -100.0
        );

        Assert.Equal(0.0, result.Y, 9);
        Assert.Equal(0.0, result.X, 9);
        Assert.Equal(0.0, result.Z, 9);
    }

    [Fact]
    public void ApplySensorNoise_PreservesChromaticityOfSingleSample()
    {
        // The noise ratio scales X/Y/Z uniformly (same trick ApplyExposureAndToneMap's own
        // tone-map ratio uses), so a single noisy sample must keep the noiseless sample's
        // chromaticity even though its luminance moved.
        var exposed = new CieXyz(3.0, 2.0, 5.0);

        var result = SpectralResolve.ApplySensorNoise(
            exposed,
            sensorNoiseAmount: 0.2,
            standardNormalSample: 0.7
        );

        var (expectedX, expectedY) = exposed.Chromaticity;
        var (actualX, actualY) = result.Chromaticity;
        Assert.Equal(expectedX, actualX, 9);
        Assert.Equal(expectedY, actualY, 9);
        Assert.NotEqual(exposed.Y, result.Y);
    }

    [Fact]
    public void ApplyExposureAndToneMap_ZeroSensorNoiseAmount_MatchesNoNoiseBehavior()
    {
        var xyz = new CieXyz(2.0, 2.0, 2.0);

        var withoutNoiseArgs = SpectralResolve.ApplyExposureAndToneMap(xyz, exposure: 1.5);
        var withZeroNoise = SpectralResolve.ApplyExposureAndToneMap(
            xyz,
            exposure: 1.5,
            ToneMapOperator.Reinhard,
            vignetting: 1.0,
            sensorNoiseAmount: 0.0,
            standardNormalSample: 42.0
        );

        Assert.Equal(withoutNoiseArgs, withZeroNoise);
    }

    [Fact]
    public void ApplyExposureAndToneMap_PositiveSensorNoise_ChangesResultFromNoiselessBaseline()
    {
        var xyz = new CieXyz(2.0, 2.0, 2.0);

        var noiseless = SpectralResolve.ApplyExposureAndToneMap(xyz, exposure: 1.0);
        var noisy = SpectralResolve.ApplyExposureAndToneMap(
            xyz,
            exposure: 1.0,
            ToneMapOperator.Reinhard,
            vignetting: 1.0,
            sensorNoiseAmount: 0.3,
            standardNormalSample: 2.0
        );

        Assert.NotEqual(noiseless, noisy);
    }

    [Fact]
    public void Dither_HalfSample_IsNoOp()
    {
        var color = new Vector3(0.5f, 0.3f, 0.7f);

        var result = SpectralResolve.Dither(color, new Vector3(0.5f), ditherAmount: 1.0 / 255.0);

        Assert.Equal(color, result);
    }

    [Fact]
    public void Dither_ZeroDitherAmount_IsNoOp()
    {
        var color = new Vector3(0.5f, 0.3f, 0.7f);

        var result = SpectralResolve.Dither(color, new Vector3(0.0f), ditherAmount: 0.0);

        Assert.Equal(color, result);
    }

    [Fact]
    public void Dither_ZeroSample_OffsetsDownByHalfDitherStep()
    {
        var color = new Vector3(0.5f, 0.5f, 0.5f);
        const double ditherAmount = 1.0 / 255.0;

        var result = SpectralResolve.Dither(color, Vector3.Zero, ditherAmount);

        Assert.Equal(0.5f - 0.5f * (float)ditherAmount, result.X, 6);
    }

    [Fact]
    public void Dither_OneSample_OffsetsUpByHalfDitherStep()
    {
        var color = new Vector3(0.5f, 0.5f, 0.5f);
        const double ditherAmount = 1.0 / 255.0;

        var result = SpectralResolve.Dither(color, Vector3.One, ditherAmount);

        Assert.Equal(0.5f + 0.5f * (float)ditherAmount, result.X, 6);
    }

    [Fact]
    public void Dither_ClampsResultToUnitRange()
    {
        var blackResult = SpectralResolve.Dither(Vector3.Zero, Vector3.Zero, ditherAmount: 1.0);
        var whiteResult = SpectralResolve.Dither(Vector3.One, Vector3.One, ditherAmount: 1.0);

        Assert.Equal(0f, blackResult.X, 6);
        Assert.Equal(1f, whiteResult.X, 6);
    }

    [Fact]
    public void Dither_DefaultDitherAmount_Is8BitCodeStep()
    {
        Assert.Equal(1.0 / 255.0, SpectralResolve.DefaultDitherAmount, 9);
    }
}
