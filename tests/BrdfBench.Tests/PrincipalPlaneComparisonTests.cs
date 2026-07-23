using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Hilke.Chromancer.BrdfBench;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.BrdfBench.Tests;

public class PrincipalPlaneComparisonTests
{
    private const int SamplesPerChannel =
        MerlBrdf.ThetaHalfSamples * MerlBrdf.ThetaDiffSamples * MerlBrdf.PhiDiffSamples;

    private const double RedScale = 1.0 / 1500.0;
    private const double GreenScale = 1.15 / 1500.0;
    private const double BlueScale = 1.66 / 1500.0;

    private static readonly SpectralRange Range = new(400.0, 700.0, 4);

    private static string WriteUniformFixture(double c)
    {
        var path = Path.Combine(Path.GetTempPath(), $"merl-fixture-{Guid.NewGuid():N}.binary");
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(MerlBrdf.ThetaHalfSamples);
            writer.Write(MerlBrdf.ThetaDiffSamples);
            writer.Write(MerlBrdf.PhiDiffSamples);

            for (var channel = 0; channel < 3; channel++)
            {
                var raw = channel switch
                {
                    0 => c / RedScale,
                    1 => c / GreenScale,
                    _ => c / BlueScale,
                };
                for (var index = 0; index < SamplesPerChannel; index++)
                    writer.Write(raw);
            }
        }

        return path;
    }

    // data[i] = i (distinct per flat index) -- same pattern MerlBrdfTests' reciprocity test
    // uses, so a wrong angle-to-direction mapping in EvaluateAt is very likely to disagree
    // with a manually constructed reference direction.
    private static string WriteIndexValuedFixture()
    {
        var path = Path.Combine(Path.GetTempPath(), $"merl-fixture-{Guid.NewGuid():N}.binary");
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(MerlBrdf.ThetaHalfSamples);
            writer.Write(MerlBrdf.ThetaDiffSamples);
            writer.Write(MerlBrdf.PhiDiffSamples);

            for (var channel = 0; channel < 3; channel++)
            for (var index = 0; index < SamplesPerChannel; index++)
                writer.Write((double)(channel * SamplesPerChannel + index));
        }

        return path;
    }

    private static ColorMatchingFunctions Cmf => CieObserver.Resample(Range);

    private static SpectralDistribution FlatIlluminant => SpectralDistribution.Constant(Range, 1.0);

    private static SpectralDistribution SomeBaseColor => SpectralDistribution.Constant(Range, 0.7);

    [Fact]
    public void Compute_ReturnsOneSweepPerIncidentElevation_WithExpectedSampleCount()
    {
        var path = WriteUniformFixture(0.3);
        try
        {
            var merl = MerlBrdf.Load(path);
            var sweeps = PrincipalPlaneComparison.Compute(
                merl,
                SomeBaseColor,
                ior: null,
                roughness: 0.2,
                Cmf,
                FlatIlluminant
            );

            Assert.Equal(BrdfSampleSet.IncidentElevationsDeg.Length, sweeps.Count);
            for (var i = 0; i < sweeps.Count; i++)
            {
                Assert.Equal(
                    BrdfSampleSet.IncidentElevationsDeg[i],
                    sweeps[i].IncidentElevationDeg
                );
                Assert.Equal(179, sweeps[i].Samples.Count); // 2*89 + 1 (the angle == 0 sample)
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Compute_AnglesSpanFullRangeAndAreStrictlySorted()
    {
        var path = WriteUniformFixture(0.3);
        try
        {
            var merl = MerlBrdf.Load(path);
            var sweeps = PrincipalPlaneComparison.Compute(
                merl,
                SomeBaseColor,
                ior: null,
                roughness: 0.2,
                Cmf,
                FlatIlluminant
            );

            foreach (var sweep in sweeps)
            {
                var angles = sweep.Samples.Select(s => s.AngleDeg).ToArray();
                Assert.Equal(-89.0, angles[0]);
                Assert.Equal(89.0, angles[^1]);
                Assert.Contains(0.0, angles);
                for (var i = 1; i < angles.Length; i++)
                    Assert.True(angles[i] > angles[i - 1], "angles must be strictly increasing");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Compute_UniformMerlFixture_MerlLuminanceEqualsTheConstantEverywhere()
    {
        const double c = 0.42;
        var path = WriteUniformFixture(c);
        try
        {
            var merl = MerlBrdf.Load(path);
            var sweeps = PrincipalPlaneComparison.Compute(
                merl,
                SomeBaseColor,
                ior: null,
                roughness: 0.2,
                Cmf,
                FlatIlluminant
            );

            // Luma weights (0.2126 + 0.7152 + 0.0722) sum to 1, so a uniform R=G=B=c fixture
            // must yield MerlLuminance == c exactly (within floating-point rounding) at
            // every sampled direction.
            foreach (var sample in sweeps.SelectMany(s => s.Samples))
                Assert.Equal(c, sample.MerlLuminance, 9);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Compute_WithoutIor_LeavesPhysicallyExactLuminanceNull()
    {
        var path = WriteUniformFixture(0.3);
        try
        {
            var merl = MerlBrdf.Load(path);
            var sweeps = PrincipalPlaneComparison.Compute(
                merl,
                SomeBaseColor,
                ior: null,
                roughness: 0.2,
                Cmf,
                FlatIlluminant
            );

            Assert.All(
                sweeps.SelectMany(s => s.Samples),
                s => Assert.Null(s.PhysicallyExactLuminance)
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Compute_WithIor_PopulatesFiniteNonNegativePhysicallyExactLuminance()
    {
        var path = WriteUniformFixture(0.3);
        try
        {
            var merl = MerlBrdf.Load(path);
            var ior = MeasuredIorPresets.Aluminium(Range);
            var sweeps = PrincipalPlaneComparison.Compute(
                merl,
                SomeBaseColor,
                ior,
                roughness: 0.2,
                Cmf,
                FlatIlluminant
            );

            Assert.All(
                sweeps.SelectMany(s => s.Samples),
                s =>
                {
                    Assert.NotNull(s.PhysicallyExactLuminance);
                    Assert.True(double.IsFinite(s.PhysicallyExactLuminance!.Value));
                    Assert.True(s.PhysicallyExactLuminance.Value >= 0.0);
                }
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(15.0)]
    [InlineData(45.0)]
    [InlineData(75.0)]
    public void Compute_PositiveAngleEqualToIncidentElevation_MatchesExactMirrorDirection(
        double thetaIDeg
    )
    {
        var path = WriteIndexValuedFixture();
        try
        {
            var merl = MerlBrdf.Load(path);
            var sweeps = PrincipalPlaneComparison.Compute(
                merl,
                SomeBaseColor,
                ior: null,
                roughness: 0.2,
                Cmf,
                FlatIlluminant
            );

            var sweep = sweeps.Single(s => s.IncidentElevationDeg == thetaIDeg);
            var sample = sweep.Samples.Single(s => s.AngleDeg == thetaIDeg);

            var thetaI = thetaIDeg * Math.PI / 180.0;
            var wi = new Vector3((float)Math.Sin(thetaI), (float)Math.Cos(thetaI), 0f);
            var wo = new Vector3(-(float)Math.Sin(thetaI), (float)Math.Cos(thetaI), 0f); // dPhi = 180
            var (r, g, b) = merl.Evaluate(wi, wo, Vector3.UnitY);
            var expected = 0.2126 * r + 0.7152 * g + 0.0722 * b;

            Assert.Equal(expected, sample.MerlLuminance, 9);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(15.0)]
    [InlineData(45.0)]
    [InlineData(75.0)]
    public void Compute_NegativeAngleEqualToIncidentElevation_MatchesExactRetroreflectionDirection(
        double thetaIDeg
    )
    {
        var path = WriteIndexValuedFixture();
        try
        {
            var merl = MerlBrdf.Load(path);
            var sweeps = PrincipalPlaneComparison.Compute(
                merl,
                SomeBaseColor,
                ior: null,
                roughness: 0.2,
                Cmf,
                FlatIlluminant
            );

            var sweep = sweeps.Single(s => s.IncidentElevationDeg == thetaIDeg);
            var sample = sweep.Samples.Single(s => s.AngleDeg == -thetaIDeg);

            var thetaI = thetaIDeg * Math.PI / 180.0;
            var wi = new Vector3((float)Math.Sin(thetaI), (float)Math.Cos(thetaI), 0f);
            var (r, g, b) = merl.Evaluate(wi, wi, Vector3.UnitY); // wo == wi -- exact retroreflection
            var expected = 0.2126 * r + 0.7152 * g + 0.0722 * b;

            Assert.Equal(expected, sample.MerlLuminance, 9);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
