namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Reference illuminant spectral power distributions, sourced from ISO/CIE 11664-2:2022
/// Table B.1. These are the CIE-published *relative* SPDs (dimensionless, normalized to
/// 100 at 560 nm) — not absolute radiometric quantities — so they are exposed as plain
/// <see cref="SpectralDistribution"/> rather than <see cref="Irradiance"/>. A light source
/// built from one of these scales it by an absolute radiometric quantity to become real
/// irradiance/radiance.
/// </summary>
public static class StandardIlluminants
{
    /// <summary>The table's native sampling: 380-780 nm, 81 bands of 5 nm each.</summary>
    public static SpectralRange NativeRange { get; } = new(380.0, 780.0, 81);

    // CIE Standard Illuminant D65, relative SPD, 380-780 nm @ 5 nm.
    private static readonly double[] D65Values =
    {
        49.9755,
        52.3118,
        54.6482,
        68.7015,
        82.7549,
        87.1204,
        91.486,
        92.4589,
        93.4318,
        90.057,
        86.6823,
        95.7736,
        104.865,
        110.936,
        117.008,
        117.41,
        117.812,
        116.336,
        114.861,
        115.392,
        115.923,
        112.367,
        108.811,
        109.082,
        109.354,
        108.578,
        107.802,
        106.296,
        104.79,
        106.239,
        107.689,
        106.047,
        104.405,
        104.225,
        104.046,
        102.023,
        100.0,
        98.1671,
        96.3342,
        96.0611,
        95.788,
        92.2368,
        88.6856,
        89.3459,
        90.0062,
        89.8026,
        89.5991,
        88.6489,
        87.6987,
        85.4936,
        83.2886,
        83.4939,
        83.6992,
        81.863,
        80.0268,
        80.1207,
        80.2146,
        81.2462,
        82.2778,
        80.281,
        78.2842,
        74.0027,
        69.7213,
        70.6652,
        71.6091,
        72.979,
        74.349,
        67.9765,
        61.604,
        65.7448,
        69.8856,
        72.4863,
        75.087,
        69.3398,
        63.5927,
        55.0054,
        46.4182,
        56.6118,
        66.8054,
        65.0941,
        63.3828,
    };

    /// <summary>CIE Standard Illuminant D65 (average daylight, ~6504 K correlated color
    /// temperature) at its native 5 nm / 380-780 nm sampling.</summary>
    public static SpectralDistribution D65Native { get; } = new(NativeRange, D65Values);

    /// <summary>D65 resampled onto <paramref name="target"/>.</summary>
    public static SpectralDistribution D65(SpectralRange target) => D65Native.Resample(target);
}
