using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Precomputed transmittance-to-space table: a 64x64 grid over (height above the ground
/// sphere, cosine of the zenith angle), each cell holding the per-band transmittance from
/// that point straight toward the top of the atmosphere. Backs
/// <see cref="ClearSkyAtmosphere.Transmittance"/> and every "transmittance to sun" lookup
/// inside <see cref="AtmosphereRayMarch.IntegrateScatteredLuminance"/> -- the same staged-LUT
/// architecture S. Hillaire's reference implementation uses (a real precomputed table sampled
/// during marching, not re-integrated from scratch every ray-march step).
///
/// Uses a linear grid over both axes, not Bruneton/Hillaire's nonlinear rho/d remap: that
/// remap exists purely to concentrate GPU texture texels near the horizon for a small
/// *realtime* texture (e.g. 256x64); a CPU one-time table has no texel budget to protect, so
/// a plain 64x64 linear grid is used instead -- deliberately simpler than the reference.
/// </summary>
internal sealed class TransmittanceLut
{
    private const int HeightSamples = 64;
    private const int CosZenithSamples = 64;
    private const int RayMarchSampleCount = 40;

    private readonly double _maxHeightM;
    private readonly SpectralDistribution[] _grid; // [heightIndex * CosZenithSamples + cosZenithIndex]

    private TransmittanceLut(double maxHeightM, SpectralDistribution[] grid)
    {
        _maxHeightM = maxHeightM;
        _grid = grid;
    }

    public static TransmittanceLut Build(
        SpectralRange range,
        SpectralDistribution rayleighCoefficientAtSeaLevel,
        SpectralDistribution ozoneAbsorptionAtPeakDensity
    )
    {
        var maxHeightM = AtmosphereMedium.TopRadiusM - AtmosphereMedium.BottomRadiusM;
        var grid = new SpectralDistribution[HeightSamples * CosZenithSamples];

        for (var h = 0; h < HeightSamples; h++)
        {
            var heightM = maxHeightM * h / (HeightSamples - 1);
            for (var c = 0; c < CosZenithSamples; c++)
            {
                var cosZenith = -1.0 + 2.0 * c / (CosZenithSamples - 1);
                grid[h * CosZenithSamples + c] = AtmosphereRayMarch.IntegrateOpticalDepthOnly(
                    range,
                    rayleighCoefficientAtSeaLevel,
                    ozoneAbsorptionAtPeakDensity,
                    heightM,
                    cosZenith,
                    RayMarchSampleCount
                );
            }
        }

        return new TransmittanceLut(maxHeightM, grid);
    }

    /// <summary>Bilinearly interpolated transmittance at (<paramref name="heightM"/>,
    /// <paramref name="cosZenith"/>), clamped to the grid's domain.</summary>
    public SpectralDistribution Sample(double heightM, double cosZenith)
    {
        var hf = Math.Clamp(heightM / _maxHeightM, 0.0, 1.0) * (HeightSamples - 1);
        var cf = Math.Clamp((cosZenith + 1.0) / 2.0, 0.0, 1.0) * (CosZenithSamples - 1);

        var h0 = (int)Math.Floor(hf);
        var h1 = Math.Min(h0 + 1, HeightSamples - 1);
        var c0 = (int)Math.Floor(cf);
        var c1 = Math.Min(c0 + 1, CosZenithSamples - 1);
        var th = hf - h0;
        var tc = cf - c0;

        var v00 = _grid[h0 * CosZenithSamples + c0];
        var v01 = _grid[h0 * CosZenithSamples + c1];
        var v10 = _grid[h1 * CosZenithSamples + c0];
        var v11 = _grid[h1 * CosZenithSamples + c1];

        var v0 = v00 * (1.0 - tc) + v01 * tc;
        var v1 = v10 * (1.0 - tc) + v11 * tc;
        return v0 * (1.0 - th) + v1 * th;
    }
}
