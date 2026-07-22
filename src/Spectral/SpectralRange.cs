using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Defines a stratified wavelength sampling: <see cref="SampleCount"/> equal-width bands
/// spanning [<see cref="MinNm"/>, <see cref="MaxNm"/>] nm, each represented by its band
/// center. This is the sampling grid every <see cref="SpectralDistribution"/> is tagged
/// with; two distributions can only be combined when their <see cref="SpectralRange"/>
/// values are equal — mismatched ranges are a runtime error (data, not a type), unlike
/// mismatched physical units, which the <see cref="Radiance"/>/<see cref="Irradiance"/>
/// wrapper types make a compile error.
/// </summary>
public readonly struct SpectralRange : IEquatable<SpectralRange>
{
    public double MinNm { get; }
    public double MaxNm { get; }
    public int SampleCount { get; }

    public SpectralRange(double minNm, double maxNm, int sampleCount)
    {
        if (!(maxNm > minNm))
            throw new ArgumentOutOfRangeException(
                nameof(maxNm),
                "maxNm must be greater than minNm."
            );
        if (sampleCount < 1)
            throw new ArgumentOutOfRangeException(
                nameof(sampleCount),
                "sampleCount must be at least 1."
            );

        MinNm = minNm;
        MaxNm = maxNm;
        SampleCount = sampleCount;
    }

    /// <summary>Width, in nm, of a single band.</summary>
    public double BandWidthNm => (MaxNm - MinNm) / SampleCount;

    /// <summary>Wavelength, in nm, at the center of band <paramref name="index"/>.</summary>
    public double WavelengthAtNm(int index)
    {
        if ((uint)index >= (uint)SampleCount)
            throw new ArgumentOutOfRangeException(nameof(index));

        return MinNm + (index + 0.5) * BandWidthNm;
    }

    /// <summary>The visible spectrum, 380-780 nm, sampled at the renderer's default of 32 bands.</summary>
    public static SpectralRange Default { get; } = new(380.0, 780.0, 32);

    public bool Equals(SpectralRange other) =>
        MinNm.Equals(other.MinNm) && MaxNm.Equals(other.MaxNm) && SampleCount == other.SampleCount;

    public override bool Equals(object? obj) => obj is SpectralRange other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(MinNm, MaxNm, SampleCount);

    public static bool operator ==(SpectralRange left, SpectralRange right) => left.Equals(right);

    public static bool operator !=(SpectralRange left, SpectralRange right) => !left.Equals(right);

    public override string ToString() => $"[{MinNm}-{MaxNm}nm x{SampleCount}]";
}
