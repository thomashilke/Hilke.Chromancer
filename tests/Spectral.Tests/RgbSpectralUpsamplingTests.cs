using System;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Spectral.Tests;

public class RgbSpectralUpsamplingTests
{
    private static readonly SpectralRange Range = SpectralRange.Default;
    private static readonly ColorMatchingFunctions Cmf = CieObserver.Resample(Range);
    private static readonly SpectralDistribution Illuminant = StandardIlluminants.D65(Range);

    private static (double x, double y) ReintegratedChromaticity(SigmoidPolynomial polynomial)
    {
        var reflectance = polynomial.ToDistribution(Range);
        var normalization = (Illuminant * Cmf.YBar).Integrate();
        var xyz = Cmf.Integrate(reflectance * Illuminant);
        return new CieXyz(
            xyz.X / normalization,
            xyz.Y / normalization,
            xyz.Z / normalization
        ).Chromaticity;
    }

    [Fact]
    public void ReferenceIlluminantPerBand_WeightsWhiteReflectanceToExactlyOne()
    {
        var polynomial = RgbSpectralUpsampling.Fit(1.0, 1.0, 1.0, Range, Cmf, Illuminant);
        var reflectance = polynomial.ToDistribution(Range);
        var referenceIlluminant = RgbSpectralUpsampling.ReferenceIlluminantPerBand(Range, Cmf);

        // A white environment texel, reconstructed the same way lambertian.glsl/
        // metallic_roughness.glsl do (sigmoid * uEnvironmentIlluminant[band], summed
        // against yBar), must land on exactly Y=1 -- matching LinearRgbToXyz's own
        // white=1 normalization -- not Integrate(yBar) (~105), which is what a shader
        // gets if it omits the per-band illuminant weight entirely. Every hand-tuned
        // EnvironmentLight.Intensity constant depends on this holding.
        var y = Cmf.Integrate(reflectance * referenceIlluminant).Y;
        Assert.Equal(1.0, y, 2);
    }

    [Fact]
    public void Fit_White_ReproducesTheD65WhitePointChromaticity()
    {
        var polynomial = RgbSpectralUpsampling.Fit(1.0, 1.0, 1.0, Range, Cmf, Illuminant);
        var (x, y) = ReintegratedChromaticity(polynomial);

        // Published D65 white point (ISO/CIE 11664-2:2022), same reference CieObserverTests
        // checks the raw CMF/illuminant pair against.
        Assert.Equal(0.3127, x, 2);
        Assert.Equal(0.3290, y, 2);
    }

    [Fact]
    public void Fit_White_ProducesNearUniformReflectanceCloseToOne()
    {
        var polynomial = RgbSpectralUpsampling.Fit(1.0, 1.0, 1.0, Range, Cmf, Illuminant);
        var reflectance = polynomial.ToDistribution(Range);

        // A flat, unit reflectance spectrum is the exact solution for white — checking the
        // reflectance *values* (not raw coefficients) is what actually matters: many
        // different (C0,C1,C2) combinations can saturate to a flat-looking curve, so pinning
        // down "C1/C2 near zero" would test an implementation detail, not the real invariant.
        for (var i = 0; i < reflectance.Count; i++)
            Assert.True(reflectance[i] > 0.95, $"band {i} = {reflectance[i]}");
    }

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(0.5, 0.5, 0.5)]
    [InlineData(1.0, 1.0, 1.0)]
    public void Fit_Neutral_ReproducesNeutralChromaticity(double r, double g, double b)
    {
        var polynomial = RgbSpectralUpsampling.Fit(r, g, b, Range, Cmf, Illuminant);
        var (x, y) = ReintegratedChromaticity(polynomial);

        // Any neutral gray must reproduce (~)the illuminant's own chromaticity, regardless
        // of brightness (black is degenerate: chromaticity is only meaningfully checked away
        // from zero, but the fit shouldn't throw or produce NaN even there).
        if (r > 0.0)
        {
            Assert.Equal(0.3127, x, 2);
            Assert.Equal(0.3290, y, 2);
        }
        else
        {
            Assert.False(double.IsNaN(x));
            Assert.False(double.IsNaN(y));
        }
    }

    [Fact]
    public void Fit_ReflectanceStaysWithinZeroToOneEverywhere()
    {
        // Structural guarantee of the sigmoid model, not just this particular fit — but
        // worth pinning down for a saturated, hard-to-reproduce color.
        var polynomial = RgbSpectralUpsampling.Fit(1.0, 0.0, 0.0, Range, Cmf, Illuminant);
        var reflectance = polynomial.ToDistribution(Range);

        for (var i = 0; i < reflectance.Count; i++)
        {
            Assert.True(reflectance[i] >= 0.0, $"band {i} = {reflectance[i]}");
            Assert.True(reflectance[i] <= 1.0, $"band {i} = {reflectance[i]}");
        }
    }

    [Fact]
    public void Fit_SaturatedRed_ReproducesRedHueDirectionApproximately()
    {
        var polynomial = RgbSpectralUpsampling.Fit(1.0, 0.0, 0.0, Range, Cmf, Illuminant);
        var (x, y) = ReintegratedChromaticity(polynomial);

        // A smooth quadratic-sigmoid spectrum cannot hit saturated sRGB red (0.6400, 0.3300)
        // exactly (that needs a spectral spike), but the reintegrated chromaticity should
        // land clearly toward red: substantially higher x than the D65 white point (0.3127).
        // (y for the *exact* red primary is actually slightly *above* white's — 0.3300 vs
        // 0.3290 — so y is not a useful "toward red" signal here.)
        Assert.True(x > 0.45, $"x={x}");
    }

    [Fact]
    public void Fit_IsDeterministic()
    {
        var a = RgbSpectralUpsampling.Fit(0.2, 0.6, 0.9, Range, Cmf, Illuminant);
        var b = RgbSpectralUpsampling.Fit(0.2, 0.6, 0.9, Range, Cmf, Illuminant);

        Assert.Equal(a, b);
    }

    [Fact]
    public void Fit_MismatchedCmfRange_Throws()
    {
        var otherRange = new SpectralRange(380.0, 780.0, 16);
        var otherCmf = CieObserver.Resample(otherRange);

        Assert.Throws<ArgumentException>(() =>
            RgbSpectralUpsampling.Fit(0.5, 0.5, 0.5, Range, otherCmf, Illuminant)
        );
    }

    [Fact]
    public void Fit_MismatchedIlluminantRange_Throws()
    {
        var otherRange = new SpectralRange(380.0, 780.0, 16);
        var otherIlluminant = StandardIlluminants.D65(otherRange);

        Assert.Throws<ArgumentException>(() =>
            RgbSpectralUpsampling.Fit(0.5, 0.5, 0.5, Range, Cmf, otherIlluminant)
        );
    }

    [Fact]
    public void FitIlluminant_HdrWhite_ReproducesD65WhitePointChromaticityAndMagnitude()
    {
        // Genuinely HDR -- Fit's [0,1]-clamped domain cannot represent this radiance
        // directly, but FitIlluminant's separate Scale should let the reconstruction
        // (sigmoid * Scale) recover it, not just its chromaticity.
        const double radiance = 5.0;
        var (polynomial, scale) = RgbSpectralUpsampling.FitIlluminant(
            radiance,
            radiance,
            radiance,
            Range,
            Cmf,
            Illuminant
        );

        Assert.True(scale > 1.0, $"expected an HDR input to produce Scale > 1, got {scale}");

        var (x, y) = ReintegratedChromaticity(polynomial);
        Assert.Equal(0.3127, x, 2);
        Assert.Equal(0.3290, y, 2);

        var reflectance = polynomial.ToDistribution(Range);
        var normalization = (Illuminant * Cmf.YBar).Integrate();
        var reintegratedY = Cmf.Integrate(reflectance * Illuminant).Y / normalization;
        var reconstructedRadiance = reintegratedY * scale;

        Assert.Equal(radiance, reconstructedRadiance, 2);
    }

    [Fact]
    public void FitIlluminant_Zero_ReturnsZeroScale()
    {
        var (_, scale) = RgbSpectralUpsampling.FitIlluminant(0.0, 0.0, 0.0, Range, Cmf, Illuminant);
        Assert.Equal(0.0, scale);
    }

    [Fact]
    public void FitIlluminant_NormalizesByTwiceThePeakChannel()
    {
        // The normalization step is exact (only the subsequent sigmoid fit of the
        // resulting shape is approximate) -- Scale should equal 2*max(r,g,b) exactly.
        var (_, scale) = RgbSpectralUpsampling.FitIlluminant(0.2, 0.6, 0.1, Range, Cmf, Illuminant);
        Assert.Equal(1.2, scale, 9);
    }
}
