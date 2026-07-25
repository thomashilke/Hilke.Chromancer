using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class SpectralMetallicRoughnessShadingTests
{
    private static readonly SpectralRange Range = SpectralRange.Default;

    [Fact]
    public void Shade_IsZero_WhenLightDirectionIsBelowTheHorizon()
    {
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;
        var wi = new Vector3(0f, -1f, 0f);

        var xyz = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.3,
            lightDirection: wi,
            viewDirection: n,
            normal: n,
            cmf
        );

        Assert.Equal(CieXyz.Zero, xyz);
    }

    [Fact]
    public void Shade_IsZero_WhenViewDirectionIsBelowTheHorizon()
    {
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;
        var wo = new Vector3(0f, -1f, 0f);

        var xyz = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.3,
            lightDirection: n,
            viewDirection: wo,
            normal: n,
            cmf
        );

        Assert.Equal(CieXyz.Zero, xyz);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public void Shade_AtNormalIncidenceRetroreflection_MatchesManualDGFComposition(double metallic)
    {
        // wi = wo = n puts the half-vector exactly on the macro normal (cosThetaM = 1,
        // cosThetaIH = 1 so the Schlick term (1 - cosThetaIH)^5 vanishes and F = F0
        // exactly) -- evaluate the model's own D/G building blocks (same GGX/Smith math
        // Hilke.Chromancer.Materials.MicrofacetBrdf uses) independently, and confirm Shade wires them into
        // diffuse + specular with no bugs in the composition. Mirrors
        // Hilke.Chromancer.Materials.Tests.MicrofacetBrdfTests's "manual D*G*F composition" pattern.
        const double roughness = 0.3;
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;

        var xyz = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic,
            roughness,
            n,
            n,
            n,
            cmf
        );

        var alpha = roughness * roughness;
        var d = MicrofacetDistribution.D(MicrofacetDistributionType.Ggx, 1.0, alpha);
        var g = MicrofacetDistribution.G(MicrofacetDistributionType.Ggx, 1.0, 1.0, alpha);

        var samples = new double[Range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
        {
            var bandF0 = 0.04 + (baseColor[i] - 0.04) * metallic;
            var diffuse = (1.0 - bandF0) * (1.0 - metallic) * baseColor[i] / System.Math.PI;
            var specular = bandF0 * d * g / 4.0;
            samples[i] = illuminant[i] * (diffuse + specular);
        }
        var expected = cmf.Integrate(new SpectralDistribution(Range, samples));

        Assert.Equal(expected.X, xyz.X, 9);
        Assert.Equal(expected.Y, xyz.Y, 9);
        Assert.Equal(expected.Z, xyz.Z, 9);
    }

    [Fact]
    public void Shade_AtRetroreflection_LuminanceDecreasesAsRoughnessIncreases()
    {
        // GGX D(cosThetaM=1, alpha) = 1/(pi*alpha^2) -- monotonically decreasing in alpha,
        // so a rougher fully-metallic surface has a dimmer specular peak exactly at the
        // mirror direction (energy spreads into a wider lobe instead).
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;

        var smooth = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.1,
            lightDirection: n,
            viewDirection: n,
            normal: n,
            cmf
        );
        var rough = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.8,
            lightDirection: n,
            viewDirection: n,
            normal: n,
            cmf
        );

        Assert.True(smooth.Luminance > rough.Luminance);
    }

    [Fact]
    public void Shade_MultiScatterCompensationOmitted_DefaultsToDisabled()
    {
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;

        var omitted = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.6,
            n,
            n,
            n,
            cmf
        );
        var explicitlyDisabled = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.6,
            n,
            n,
            n,
            cmf,
            multiScatterCompensation: false
        );

        Assert.Equal(explicitlyDisabled, omitted);
    }

    [Fact]
    public void Shade_WhenCompensationEnabled_ProducesHigherLuminance_ThanDisabled()
    {
        // Same additive-only reasoning as Materials.Tests.MicrofacetBrdfTests's matching
        // test: the compensation lobe only ever recovers energy, never removes any.
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;

        var disabled = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.6,
            n,
            n,
            n,
            cmf,
            multiScatterCompensation: false
        );
        var enabled = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.6,
            n,
            n,
            n,
            cmf,
            multiScatterCompensation: true
        );

        Assert.True(
            enabled.Y > disabled.Y,
            $"compensated luminance {enabled.Y} should exceed uncompensated {disabled.Y}."
        );
    }

    [Fact]
    public void Shade_WhenCompensationEnabled_MatchesManualKullaContyComposition()
    {
        // Same setup/rationale as Shade_AtNormalIncidenceRetroreflection_MatchesManualDGFComposition,
        // extended with the Kulla & Conty term using Schlick's closed-form Favg = F0 + (1 - F0) / 21.
        const double roughness = 0.6;
        const double metallic = 1.0;
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;

        var xyz = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic,
            roughness,
            n,
            n,
            n,
            cmf,
            multiScatterCompensation: true
        );

        var alpha = roughness * roughness;
        var d = MicrofacetDistribution.D(MicrofacetDistributionType.Ggx, 1.0, alpha);
        var g = MicrofacetDistribution.G(MicrofacetDistributionType.Ggx, 1.0, 1.0, alpha);
        var ess = MicrofacetDistribution.Ess(1.0, alpha);
        var eavg = MicrofacetDistribution.Eavg(alpha);
        var multiScatterShape = (1.0 - ess) * (1.0 - ess) / (System.Math.PI * (1.0 - eavg));

        var samples = new double[Range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
        {
            var bandF0 = 0.04 + (baseColor[i] - 0.04) * metallic;
            var favg = bandF0 + (1.0 - bandF0) / 21.0;
            var fms = favg * favg * eavg / (1.0 - (favg * (1.0 - eavg)));
            var diffuse = (1.0 - bandF0) * (1.0 - metallic) * baseColor[i] / System.Math.PI;
            var specular = (bandF0 * d * g / 4.0) + (fms * multiScatterShape);
            samples[i] = illuminant[i] * (diffuse + specular);
        }
        var expected = cmf.Integrate(new SpectralDistribution(Range, samples));

        Assert.Equal(expected.X, xyz.X, 9);
        Assert.Equal(expected.Y, xyz.Y, 9);
        Assert.Equal(expected.Z, xyz.Z, 9);
    }

    [Fact]
    public void Shade_WithBeckmannDistribution_MatchesManualComposition()
    {
        // Same "manual D*G*F composition" pattern as
        // Shade_AtNormalIncidenceRetroreflection_MatchesManualDGFComposition, but for the
        // Beckmann distribution instead of the default GGX -- confirms the distribution
        // parameter actually threads through to D/G rather than being ignored.
        const double roughness = 0.4;
        const double metallic = 1.0;
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;

        var xyz = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic,
            roughness,
            n,
            n,
            n,
            cmf,
            distribution: MicrofacetDistributionType.Beckmann
        );

        var alpha = roughness * roughness;
        var d = MicrofacetDistribution.D(MicrofacetDistributionType.Beckmann, 1.0, alpha);
        var g = MicrofacetDistribution.G(MicrofacetDistributionType.Beckmann, 1.0, 1.0, alpha);

        var samples = new double[Range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
        {
            var bandF0 = 0.04 + (baseColor[i] - 0.04) * metallic;
            var diffuse = (1.0 - bandF0) * (1.0 - metallic) * baseColor[i] / System.Math.PI;
            var specular = bandF0 * d * g / 4.0;
            samples[i] = illuminant[i] * (diffuse + specular);
        }
        var expected = cmf.Integrate(new SpectralDistribution(Range, samples));

        Assert.Equal(expected.X, xyz.X, 9);
        Assert.Equal(expected.Y, xyz.Y, 9);
        Assert.Equal(expected.Z, xyz.Z, 9);
    }

    [Fact]
    public void Shade_WithLambertianFacets_MatchesOrenNayarGeometricFactorComposition()
    {
        const double roughness = 0.6;
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;
        var wi = Vector3.Normalize(new Vector3(0.3f, 1f, 0.1f));
        var wo = Vector3.Normalize(new Vector3(-0.2f, 1f, 0.4f));
        var cosThetaI = Vector3.Dot(wi, n);
        var cosThetaO = Vector3.Dot(wo, n);

        var xyz = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 0.0,
            roughness,
            lightDirection: wi,
            viewDirection: wo,
            normal: n,
            cmf,
            facets: MicrofacetReflectanceType.Lambertian
        );

        var geometricFactor = OrenNayarDistribution.GeometricFactor(
            wi,
            wo,
            n,
            cosThetaI,
            cosThetaO,
            roughness
        );
        var samples = new double[Range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
        {
            var diffuse = baseColor[i] * geometricFactor / System.Math.PI;
            samples[i] = illuminant[i] * diffuse * cosThetaI;
        }
        var expected = cmf.Integrate(new SpectralDistribution(Range, samples));

        Assert.Equal(expected.X, xyz.X, 9);
        Assert.Equal(expected.Y, xyz.Y, 9);
        Assert.Equal(expected.Z, xyz.Z, 9);
    }

    [Fact]
    public void Shade_WithLambertianFacets_AtZeroRoughness_MatchesSpectralLambertianShading()
    {
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;
        var wi = Vector3.Normalize(new Vector3(0.3f, 1f, 0.1f));
        var wo = Vector3.Normalize(new Vector3(-0.2f, 1f, 0.4f));
        var cosThetaI = Vector3.Dot(wi, n);

        var xyz = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 0.0,
            roughness: 0.0,
            lightDirection: wi,
            viewDirection: wo,
            normal: n,
            cmf,
            facets: MicrofacetReflectanceType.Lambertian
        );
        var expected = SpectralLambertianShading.Shade(illuminant, baseColor, cosThetaI, cmf);

        Assert.Equal(expected.X, xyz.X, 9);
        Assert.Equal(expected.Y, xyz.Y, 9);
        Assert.Equal(expected.Z, xyz.Z, 9);
    }

    [Fact]
    public void Shade_WithLambertianFacets_IgnoresMetallicAndMultiScatterCompensation()
    {
        var cmf = CieObserver.Resample(Range);
        var illuminant = StandardIlluminants.D65(Range);
        var baseColor = SpectralDistribution.Constant(Range, 0.8);
        var n = Vector3.UnitY;
        var wi = Vector3.Normalize(new Vector3(0.3f, 1f, 0.1f));
        var wo = Vector3.Normalize(new Vector3(-0.2f, 1f, 0.4f));

        var dielectric = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 0.0,
            roughness: 0.6,
            lightDirection: wi,
            viewDirection: wo,
            normal: n,
            cmf,
            multiScatterCompensation: false,
            facets: MicrofacetReflectanceType.Lambertian
        );
        var metallicCompensated = SpectralMetallicRoughnessShading.Shade(
            illuminant,
            baseColor,
            metallic: 1.0,
            roughness: 0.6,
            lightDirection: wi,
            viewDirection: wo,
            normal: n,
            cmf,
            multiScatterCompensation: true,
            facets: MicrofacetReflectanceType.Lambertian
        );

        Assert.Equal(dielectric, metallicCompensated);
    }
}
