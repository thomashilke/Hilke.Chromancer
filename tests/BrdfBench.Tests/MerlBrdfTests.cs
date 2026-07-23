using System;
using System.IO;
using System.Numerics;
using Hilke.Chromancer.BrdfBench;
using Xunit;

namespace Hilke.Chromancer.BrdfBench.Tests;

public class MerlBrdfTests
{
    private const int SamplesPerChannel =
        MerlBrdf.ThetaHalfSamples * MerlBrdf.ThetaDiffSamples * MerlBrdf.PhiDiffSamples; // 1,458,000

    private const double RedScale = 1.0 / 1500.0;
    private const double GreenScale = 1.15 / 1500.0;
    private const double BlueScale = 1.66 / 1500.0;

    // Writes a synthetic MERL .binary file: a (90,90,180) header followed by
    // 3*SamplesPerChannel doubles, each produced by valueAt(channel, index).
    private static string WriteSyntheticFile(Func<int, int, double> valueAt)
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
                writer.Write(valueAt(channel, index));
        }

        return path;
    }

    private static string WriteMismatchedHeaderFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"merl-fixture-{Guid.NewGuid():N}.binary");
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            // Any triple whose product != SamplesPerChannel.
            writer.Write(9);
            writer.Write(9);
            writer.Write(18);
        }

        return path;
    }

    [Fact]
    public void Load_RejectsMismatchedHeaderDimensions()
    {
        var path = WriteMismatchedHeaderFile();
        try
        {
            Assert.Throws<InvalidDataException>(() => MerlBrdf.Load(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Evaluate_UniformFixture_ReturnsConstantRegardlessOfDirection()
    {
        const double c = 0.25;
        var path = WriteSyntheticFile(
            (channel, _) =>
                channel switch
                {
                    0 => c / RedScale,
                    1 => c / GreenScale,
                    _ => c / BlueScale,
                }
        );

        try
        {
            var merl = MerlBrdf.Load(path);
            var n = Vector3.UnitY;

            foreach (var (wi, wo) in BrdfSampleSet.Generate())
            {
                var (r, g, b) = merl.Evaluate(wi, wo, n);
                Assert.Equal(c, r, 9);
                Assert.Equal(c, g, 9);
                Assert.Equal(c, b, 9);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Evaluate_IsHelmholtzReciprocitySwapInvariant()
    {
        // data[i] = i (distinct per flat index) -- a wrong flat-index calculation shows up
        // as Evaluate(wi, wo, n) and Evaluate(wo, wi, n) disagreeing.
        //
        // Exact bit-for-bit equality on every one of the 612 grid pairs is NOT achievable
        // by any correct implementation: theta_half is bit-identical under swap (it comes
        // from an addition-commutative half vector), but theta_diff/phi_diff are each
        // recomputed by rotating a *different* input vector (wi vs wo) under swap, and
        // although they are mathematically equal (theta_diff) or exactly pi-shifted
        // (phi_diff, which the reciprocity fold in PhiDiffIndex removes) in exact
        // arithmetic, floating-point rounding can push a pair sitting near a quantization
        // bin edge onto either side of that edge under swap. This was confirmed
        // numerically during planning: even a faithful double-precision port mismatches on
        // ~14.5% (89/612) of this grid's pairs purely from bin-edge rounding, while
        // deliberately breaking the reciprocity fold (e.g. dropping the "phi_diff < 0 ->
        // += pi" adjustment) pushes the mismatch rate to ~97% (594/612) -- a large,
        // unambiguous gap. Asserting a majority match (comfortably above the ~14.5% noise
        // floor, comfortably below the ~97% broken-fold rate) is therefore the correct,
        // robust way to verify the fold is present and working.
        var path = WriteSyntheticFile((channel, index) => channel * SamplesPerChannel + index);

        try
        {
            var merl = MerlBrdf.Load(path);
            var n = Vector3.UnitY;

            var total = 0;
            var matches = 0;
            foreach (var (wi, wo) in BrdfSampleSet.Generate())
            {
                var forward = merl.Evaluate(wi, wo, n);
                var reversed = merl.Evaluate(wo, wi, n);
                total++;
                if (
                    AlmostEqual(forward.R, reversed.R)
                    && AlmostEqual(forward.G, reversed.G)
                    && AlmostEqual(forward.B, reversed.B)
                )
                    matches++;
            }

            var matchRate = (double)matches / total;
            Assert.True(
                matchRate >= 0.5,
                $"expected the large majority of {total} swap pairs to hit the identical MERL "
                    + $"bin (only {matches} did, {matchRate:P0}) -- the reciprocity fold looks broken"
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool AlmostEqual(double a, double b) => Math.Abs(a - b) < 1e-9;

    [Fact]
    public void Evaluate_BelowHorizon_ReturnsZero()
    {
        var path = WriteSyntheticFile((_, _) => 0.0);
        try
        {
            var merl = MerlBrdf.Load(path);
            var n = Vector3.UnitY;
            var below = new Vector3(0f, -1f, 0f);

            var incidentBelow = merl.Evaluate(below, n, n);
            Assert.Equal((0.0, 0.0, 0.0), incidentBelow);

            var viewBelow = merl.Evaluate(n, below, n);
            Assert.Equal((0.0, 0.0, 0.0), viewBelow);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
