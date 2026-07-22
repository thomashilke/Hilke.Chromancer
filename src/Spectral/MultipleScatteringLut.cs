using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Precomputed multiple-scattering table: a 32x32 grid over (height above the ground
/// sphere, cosine of the sun's zenith angle), each cell holding an energy-conserving
/// estimate of orders-of-scattering >= 2, per band. Implements S. Hillaire's
/// geometric-series approximation (EGSR 2020, Eq. 5/7/10; reference implementation
/// <c>github.com/sebh/UnrealEngineSkyAtmosphere</c>, <c>NewMultiScattCS</c>): for each grid
/// cell, average a 2nd-order single-scattering estimate over 64 deterministic stratified
/// directions (an 8x8 Fibonacci-style sphere sampling, not random -- reproducible bake), then
/// extrapolate the full infinite series <c>L2 + L2*f + L2*f^2 + ... = L2/(1-f)</c> from that
/// single 2nd-order sample.
///
/// Like <see cref="TransmittanceLut"/>, uses a linear grid over both axes rather than
/// Hillaire's nonlinear sub-uv remap -- no GPU texel budget to protect for a CPU one-time
/// table.
/// </summary>
internal sealed class MultipleScatteringLut
{
    private const int HeightSamples = 32;
    private const int SunCosZenithSamples = 32;
    private const int DirectionGridSize = 8; // 8x8 = 64 stratified sphere directions
    private const int RayMarchSampleCount = 20;

    private readonly double _maxHeightM;
    private readonly SpectralDistribution[] _grid; // [heightIndex * SunCosZenithSamples + sunCosZenithIndex]

    private MultipleScatteringLut(double maxHeightM, SpectralDistribution[] grid)
    {
        _maxHeightM = maxHeightM;
        _grid = grid;
    }

    public static MultipleScatteringLut Build(
        SpectralRange range,
        SpectralDistribution rayleighCoefficientAtSeaLevel,
        SpectralDistribution ozoneAbsorptionAtPeakDensity,
        SpectralDistribution groundAlbedo,
        TransmittanceLut transmittanceLut
    )
    {
        var maxHeightM = AtmosphereMedium.TopRadiusM - AtmosphereMedium.BottomRadiusM;
        var grid = new SpectralDistribution[HeightSamples * SunCosZenithSamples];
        var one = SpectralDistribution.Constant(range, 1.0);
        const int directionCount = DirectionGridSize * DirectionGridSize;

        for (var h = 0; h < HeightSamples; h++)
        {
            var heightM = maxHeightM * h / (HeightSamples - 1);
            var origin = new Vec3d(0.0, 0.0, heightM + AtmosphereMedium.BottomRadiusM);

            for (var sc = 0; sc < SunCosZenithSamples; sc++)
            {
                var sunCosZenith = -1.0 + 2.0 * sc / (SunCosZenithSamples - 1);
                var sinSunZenith = Math.Sqrt(Math.Max(0.0, 1.0 - sunCosZenith * sunCosZenith));
                var sunDir = new Vec3d(sinSunZenith, 0.0, sunCosZenith);

                var sumL = SpectralDistribution.Constant(range, 0.0);
                var sumMultiScatAs1 = SpectralDistribution.Constant(range, 0.0);

                for (var z = 0; z < directionCount; z++)
                {
                    var i = 0.5 + Math.Floor(z / (double)DirectionGridSize);
                    var j = 0.5 + (z % DirectionGridSize);
                    var randA = i / DirectionGridSize;
                    var randB = j / DirectionGridSize;
                    var theta = 2.0 * Math.PI * randA;
                    var phi = Math.Acos(1.0 - 2.0 * randB);
                    var sinPhi = Math.Sin(phi);
                    var dir = new Vec3d(
                        Math.Cos(theta) * sinPhi,
                        Math.Sin(theta) * sinPhi,
                        Math.Cos(phi)
                    );

                    var result = AtmosphereRayMarch.IntegrateScatteredLuminance(
                        range,
                        rayleighCoefficientAtSeaLevel,
                        ozoneAbsorptionAtPeakDensity,
                        groundAlbedo,
                        transmittanceLut,
                        multipleScatteringLut: null, // never read the not-yet-complete table
                        origin,
                        dir,
                        sunDir,
                        ground: true,
                        sampleCount: RayMarchSampleCount,
                        useAnalyticPhase: false, // isotropic phase while estimating orders >= 2
                        globalIlluminant: one // "ILLUMINANCE_IS_ONE"
                    );

                    sumL += result.L;
                    sumMultiScatAs1 += result.MultiScatAs1;
                }

                // SphereSolidAngle/directionCount (per-direction quadrature weight) times
                // IsotropicPhase = 1/(4*pi) cancels to a plain mean over the directionCount
                // samples (SphereSolidAngle = 4*pi for a full sphere).
                var fMs = sumMultiScatAs1 / directionCount;
                var l2 = sumL / directionCount;
                grid[h * SunCosZenithSamples + sc] = DivideByOneMinusFMs(l2, fMs);
            }
        }

        return new MultipleScatteringLut(maxHeightM, grid);
    }

    /// <summary>Elementwise <c>l2 / max(1 - fMs, 0.001)</c> -- the geometric series
    /// <c>L2/(1-f)</c>, clamped so a (not expected, for these Earth constants) f_ms >= 1
    /// never divides by zero or negative.</summary>
    private static SpectralDistribution DivideByOneMinusFMs(
        SpectralDistribution l2,
        SpectralDistribution fMs
    )
    {
        var result = new double[l2.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = l2[i] / Math.Max(1.0 - fMs[i], 0.001);
        return new SpectralDistribution(l2.Range, result);
    }

    /// <summary>Bilinearly interpolated multiple-scattering estimate at (<paramref name="heightM"/>,
    /// <paramref name="sunCosZenith"/>), clamped to the grid's domain.</summary>
    public SpectralDistribution Sample(double heightM, double sunCosZenith)
    {
        var hf = Math.Clamp(heightM / _maxHeightM, 0.0, 1.0) * (HeightSamples - 1);
        var sf = Math.Clamp((sunCosZenith + 1.0) / 2.0, 0.0, 1.0) * (SunCosZenithSamples - 1);

        var h0 = (int)Math.Floor(hf);
        var h1 = Math.Min(h0 + 1, HeightSamples - 1);
        var s0 = (int)Math.Floor(sf);
        var s1 = Math.Min(s0 + 1, SunCosZenithSamples - 1);
        var th = hf - h0;
        var ts = sf - s0;

        var v00 = _grid[h0 * SunCosZenithSamples + s0];
        var v01 = _grid[h0 * SunCosZenithSamples + s1];
        var v10 = _grid[h1 * SunCosZenithSamples + s0];
        var v11 = _grid[h1 * SunCosZenithSamples + s1];

        var v0 = v00 * (1.0 - ts) + v01 * ts;
        var v1 = v10 * (1.0 - ts) + v11 * ts;
        return v0 * (1.0 - th) + v1 * th;
    }
}
