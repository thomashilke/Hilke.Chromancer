using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// CLI entry point: loads MERL BRDF database samples for every material in <see
/// cref="MaterialPresets.All"/>, sweeps a fixed roughness grid, and prints a
/// <see cref="BrdfComparisonRow"/> table per material. Measurement only — no production
/// material/shader code is touched by this tool. With <c>--json &lt;path&gt;</c>, also
/// writes the same data as a <see cref="BrdfBenchReport"/> -- the sole input the
/// <c>docs/</c> pipeline's Python plotting script needs to (re)generate the BRDF-bench
/// plots and markdown pages.
/// </summary>
public static class Program
{
    // Deliberate, documented default sweep -- not a fitting/optimization search.
    private static readonly double[] RoughnessSweep =
    {
        0.05,
        0.10,
        0.15,
        0.20,
        0.30,
        0.40,
        0.60,
        0.80,
    };

    public static int Main(string[] args)
    {
        if (!TryParseArgs(args, out var merlDir, out var jsonPath))
            return 1;

        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var flatIlluminant = SpectralDistribution.Constant(range, 1.0);
        var d65 = StandardIlluminants.D65(range);

        var materialReports = new List<MaterialReport>();

        foreach (var preset in MaterialPresets.All)
        {
            var binaryPath = Path.Combine(merlDir, preset.MerlFileName);
            if (!File.Exists(binaryPath))
            {
                Console.Error.WriteLine($"skip {preset.Name}: '{binaryPath}' not found");
                continue;
            }

            var merlBrdf = MerlBrdf.Load(binaryPath);
            var rgbEstimate = HemisphericalReflectance.Estimate(merlBrdf);
            var rgbBaseColor = ReflectanceRgb.ToBaseColor(rgbEstimate, range, cmf, d65);

            var ior = preset.Ior?.Invoke(range);
            var iorBaseColor = ior.HasValue
                ? Fresnel.Spectral(1.0, ior.Value, 1.0)
                : (SpectralDistribution?)null;

            Console.WriteLine(
                $"== {preset.Name} ({preset.MerlFileName}) -- IOR data: {(ior.HasValue ? "yes" : "no, RGB-upsampled base color only")} =="
            );
            Console.WriteLine(
                "Roughness\tRgbBaseColorShaderRmse\tBrdfRmse\tLowRmse\tIorBaseColorShaderRmse\tMicrofacetRenderRmse"
            );

            var rows = new List<MetricRow>(RoughnessSweep.Length);
            BrdfComparisonRow? bestRow = null;
            foreach (var roughness in RoughnessSweep)
            {
                var row = BrdfComparisonRow.Compute(
                    preset.Name,
                    merlBrdf,
                    rgbBaseColor,
                    ior,
                    iorBaseColor,
                    roughness,
                    cmf,
                    flatIlluminant
                );
                rows.Add(MetricRow.FromComparisonRow(row));

                Console.WriteLine(
                    string.Join(
                        '\t',
                        FormatFixed(row.Roughness),
                        FormatFixed(row.RgbBaseColorShaderRmse),
                        FormatMetricOrDash(row.BrdfRmse),
                        FormatMetricOrDash(row.LowRmse),
                        FormatMetricOrDash(row.IorBaseColorShaderRmse),
                        FormatMetricOrDash(row.MicrofacetRenderRmse)
                    )
                );

                var primaryMetric = ior.HasValue ? row.LowRmse : row.RgbBaseColorShaderRmse;
                var bestPrimaryMetric = bestRow.HasValue
                    ? (ior.HasValue ? bestRow.Value.LowRmse : bestRow.Value.RgbBaseColorShaderRmse)
                    : double.PositiveInfinity;
                if (primaryMetric < bestPrimaryMetric)
                    bestRow = row;
            }

            string? bestMetricName = null;
            double? bestRoughness = null;
            double? bestMetricValue = null;
            if (bestRow.HasValue)
            {
                bestMetricName = ior.HasValue ? "LowRmse" : "RgbBaseColorShaderRmse";
                bestMetricValue = ior.HasValue
                    ? bestRow.Value.LowRmse
                    : bestRow.Value.RgbBaseColorShaderRmse;
                bestRoughness = bestRow.Value.Roughness;
                Console.WriteLine(
                    $"Best roughness (min {bestMetricName}): {FormatFixed(bestRoughness.Value)} "
                        + $"({bestMetricName}={FormatFixed(bestMetricValue.Value)})"
                );
            }

            Console.WriteLine();

            // Directional deviation sweeps at the best-fit roughness -- purely a docs/plot
            // input, so only computed when a JSON export (the sole consumer) was requested.
            IReadOnlyList<PrincipalPlaneSweep>? principalPlanes = null;
            if (jsonPath is not null && bestRoughness.HasValue)
            {
                principalPlanes = PrincipalPlaneComparison.Compute(
                    merlBrdf,
                    iorBaseColor ?? rgbBaseColor,
                    ior,
                    bestRoughness.Value,
                    cmf,
                    flatIlluminant
                );
            }

            materialReports.Add(
                new MaterialReport(
                    preset.Name,
                    preset.MerlFileName,
                    ior.HasValue,
                    rows,
                    bestMetricName,
                    bestRoughness,
                    bestMetricValue,
                    principalPlanes
                )
            );
        }

        if (materialReports.Count == 0)
        {
            Console.Error.WriteLine($"no MERL binaries found in {merlDir}");
            return 1;
        }

        if (jsonPath is not null)
        {
            var report = new BrdfBenchReport(
                DateTimeOffset.UtcNow,
                RoughnessSweep,
                materialReports
            );
            BrdfBenchReportWriter.Write(report, jsonPath);
            Console.WriteLine($"Wrote {materialReports.Count} material report(s) to {jsonPath}");
        }

        return 0;
    }

    // merlDir defaults to the local dataset's conventional path, resolved relative to the
    // current working directory (see the docs/ pipeline, which always invokes this tool
    // with the repo root as its working directory). --json is opt-in: omitting it preserves
    // this tool's original console-only behavior exactly.
    private static bool TryParseArgs(string[] args, out string merlDir, out string? jsonPath)
    {
        string? positionalMerlDir = null;
        jsonPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--json")
            {
                if (i + 1 >= args.Length)
                {
                    Console.Error.WriteLine("--json requires a path argument");
                    merlDir = "";
                    return false;
                }
                jsonPath = args[++i];
            }
            else if (positionalMerlDir is null)
            {
                positionalMerlDir = args[i];
            }
            else
            {
                Console.Error.WriteLine($"unexpected argument: '{args[i]}'");
                merlDir = "";
                return false;
            }
        }

        merlDir =
            positionalMerlDir ?? Path.Combine("assets", "datasets", "MERL-BRDF-Database", "brdfs");
        return true;
    }

    private static string FormatFixed(double value) =>
        value.ToString("F4", CultureInfo.InvariantCulture);

    private static string FormatMetricOrDash(double value) =>
        double.IsNaN(value) ? "-" : FormatFixed(value);
}
