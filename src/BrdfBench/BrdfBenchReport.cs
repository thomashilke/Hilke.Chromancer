using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// One (roughness, metrics) data point, JSON-serializable. Mirrors <see
/// cref="BrdfComparisonRow"/> but replaces its <see cref="double.NaN"/> "not applicable"
/// sentinel (used for the four IOR-only metrics on RGB-only materials) with <c>null</c> --
/// <see cref="double.NaN"/> has no standard JSON representation and
/// <see cref="JsonSerializer"/> throws on it by default, whereas a nullable number round-trips
/// cleanly through any JSON consumer, including the docs pipeline's plotting script.
/// </summary>
public sealed record MetricRow(
    double Roughness,
    double RgbBaseColorShaderRmse,
    double? BrdfRmse,
    double? LowRmse,
    double? IorBaseColorShaderRmse,
    double? MicrofacetRenderRmse
)
{
    public static MetricRow FromComparisonRow(BrdfComparisonRow row) =>
        new(
            row.Roughness,
            row.RgbBaseColorShaderRmse,
            NullIfNaN(row.BrdfRmse),
            NullIfNaN(row.LowRmse),
            NullIfNaN(row.IorBaseColorShaderRmse),
            NullIfNaN(row.MicrofacetRenderRmse)
        );

    private static double? NullIfNaN(double value) => double.IsNaN(value) ? null : value;
}

/// <summary>One material's full roughness sweep plus the roughness/metric that minimizes
/// its primary metric (<see cref="BrdfComparisonRow"/>'s doc comment covers the metric
/// selection rule this mirrors), plus a directional deviation sweep at that best-fit
/// roughness (<see cref="PrincipalPlaneComparison"/>) -- null when no best roughness could
/// be determined (empty roughness sweep).</summary>
public sealed record MaterialReport(
    string Name,
    string MerlFileName,
    bool HasIor,
    IReadOnlyList<MetricRow> Rows,
    string? BestMetricName,
    double? BestRoughness,
    double? BestMetricValue,
    IReadOnlyList<PrincipalPlaneSweep>? PrincipalPlanes
);

/// <summary>Top-level export written by <c>--json</c>: every material in
/// <see cref="MaterialPresets.All"/> that had a MERL binary available, at the moment the
/// tool ran. This is the sole data contract between <c>BrdfBench</c> and the docs pipeline's
/// Python plotting script (<c>docs/tools/generate_brdf_bench_plots.py</c>) -- changing this
/// shape requires updating that script's parsing in lockstep.</summary>
public sealed record BrdfBenchReport(
    DateTimeOffset GeneratedAtUtc,
    IReadOnlyList<double> RoughnessSweep,
    IReadOnlyList<MaterialReport> Materials
);

public static class BrdfBenchReportWriter
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static void Write(BrdfBenchReport report, string path)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(fullPath, JsonSerializer.Serialize(report, Options));
    }
}
