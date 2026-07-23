using System;
using System.IO;
using System.Text.Json;
using Hilke.Chromancer.BrdfBench;
using Hilke.Chromancer.Spectral;
using Xunit;

namespace Hilke.Chromancer.BrdfBench.Tests;

public class BrdfBenchReportTests
{
    private static readonly SpectralRange Range = new(400.0, 700.0, 4);

    // A uniform-reflectance MERL fixture (see MerlBrdfTests' identical pattern) -- the
    // exact values evaluated don't matter for these tests, only that BrdfComparisonRow.Compute
    // runs its real pipeline and produces NaN for the IOR-only metrics when ior is null,
    // and finite values when it isn't.
    private static string WriteUniformMerlFixture(double c)
    {
        const int samplesPerChannel =
            MerlBrdf.ThetaHalfSamples * MerlBrdf.ThetaDiffSamples * MerlBrdf.PhiDiffSamples;
        const double redScale = 1.0 / 1500.0;
        const double greenScale = 1.15 / 1500.0;
        const double blueScale = 1.66 / 1500.0;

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
                    0 => c / redScale,
                    1 => c / greenScale,
                    _ => c / blueScale,
                };
                for (var index = 0; index < samplesPerChannel; index++)
                    writer.Write(raw);
            }
        }

        return path;
    }

    [Fact]
    public void MetricRow_FromComparisonRow_MapsNaNMetricsToNull_ForRgbOnlyMaterial()
    {
        var path = WriteUniformMerlFixture(0.3);
        try
        {
            var merl = MerlBrdf.Load(path);
            var cmf = CieObserver.Resample(Range);
            var flatIlluminant = SpectralDistribution.Constant(Range, 1.0);
            var rgbBaseColor = SpectralDistribution.Constant(Range, 0.3);

            // ior: null reproduces an RGB-only material (e.g. Brass) -- BrdfRmse/LowRmse/
            // IorBaseColorShaderRmse/MicrofacetRenderRmse all come back as double.NaN.
            var row = BrdfComparisonRow.Compute(
                "Brass",
                merl,
                rgbBaseColor,
                ior: null,
                iorBaseColor: null,
                roughness: 0.2,
                cmf,
                flatIlluminant
            );

            var metricRow = MetricRow.FromComparisonRow(row);

            Assert.Equal(0.2, metricRow.Roughness);
            Assert.False(double.IsNaN(metricRow.RgbBaseColorShaderRmse));
            Assert.Null(metricRow.BrdfRmse);
            Assert.Null(metricRow.LowRmse);
            Assert.Null(metricRow.IorBaseColorShaderRmse);
            Assert.Null(metricRow.MicrofacetRenderRmse);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MetricRow_FromComparisonRow_PreservesFiniteMetrics_ForIorBackedMaterial()
    {
        var path = WriteUniformMerlFixture(0.3);
        try
        {
            var merl = MerlBrdf.Load(path);
            var cmf = CieObserver.Resample(Range);
            var flatIlluminant = SpectralDistribution.Constant(Range, 1.0);
            var rgbBaseColor = SpectralDistribution.Constant(Range, 0.3);
            var ior = ComplexIor.Dielectric(Range, 1.5);
            var iorBaseColor = Fresnel.Spectral(1.0, ior, 1.0);

            var row = BrdfComparisonRow.Compute(
                "Aluminium",
                merl,
                rgbBaseColor,
                ior,
                iorBaseColor,
                roughness: 0.2,
                cmf,
                flatIlluminant
            );

            var metricRow = MetricRow.FromComparisonRow(row);

            Assert.NotNull(metricRow.BrdfRmse);
            Assert.NotNull(metricRow.LowRmse);
            Assert.NotNull(metricRow.IorBaseColorShaderRmse);
            Assert.NotNull(metricRow.MicrofacetRenderRmse);
            Assert.False(double.IsNaN(metricRow.BrdfRmse!.Value));
            Assert.False(double.IsNaN(metricRow.LowRmse!.Value));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Writer_RoundTripsThroughJson_WithNullNotNaNForMissingMetrics()
    {
        var report = new BrdfBenchReport(
            GeneratedAtUtc: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            RoughnessSweep: new[] { 0.05, 0.10 },
            Materials: new[]
            {
                new MaterialReport(
                    "Brass",
                    "brass.binary",
                    HasIor: false,
                    Rows: new[] { new MetricRow(0.05, 236950.1687, null, null, null, null) },
                    BestMetricName: "RgbBaseColorShaderRmse",
                    BestRoughness: 0.05,
                    BestMetricValue: 236950.1687,
                    PrincipalPlanes: null
                ),
            }
        );

        var path = Path.Combine(Path.GetTempPath(), $"brdf-bench-report-{Guid.NewGuid():N}.json");
        try
        {
            BrdfBenchReportWriter.Write(report, path);

            var json = File.ReadAllText(path);
            Assert.DoesNotContain("NaN", json, StringComparison.Ordinal);

            using var doc = JsonDocument.Parse(json);
            var row = doc.RootElement.GetProperty("Materials")[0].GetProperty("Rows")[0];
            Assert.Equal(JsonValueKind.Null, row.GetProperty("BrdfRmse").ValueKind);
            Assert.Equal(236950.1687, row.GetProperty("RgbBaseColorShaderRmse").GetDouble());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Writer_CreatesMissingParentDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"brdf-bench-dir-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "nested", "results.json");
        var report = new BrdfBenchReport(
            DateTimeOffset.UtcNow,
            Array.Empty<double>(),
            Array.Empty<MaterialReport>()
        );

        try
        {
            BrdfBenchReportWriter.Write(report, path);

            Assert.True(File.Exists(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
