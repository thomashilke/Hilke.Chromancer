using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// An N-sample vector of spectral values tagged with the <see cref="SpectralRange"/> it was
/// sampled on. This is the generic numeric carrier for spectral quantities (radiance,
/// irradiance, reflectance, complex-IOR components, ...); the physically-tagged unit
/// wrapper types (<see cref="Radiance"/>, <see cref="Irradiance"/>) restrict which
/// operations are legal so incompatible physical quantities cannot be added together.
/// </summary>
public readonly struct SpectralDistribution
{
    private readonly double[] _samples;

    public SpectralRange Range { get; }

    public SpectralDistribution(SpectralRange range, ReadOnlySpan<double> samples)
    {
        if (samples.Length != range.SampleCount)
            throw new ArgumentException(
                $"Expected {range.SampleCount} samples, got {samples.Length}.",
                nameof(samples)
            );

        Range = range;
        _samples = samples.ToArray();
    }

    private SpectralDistribution(SpectralRange range, double[] ownedSamples)
    {
        Range = range;
        _samples = ownedSamples;
    }

    public int Count => Range.SampleCount;

    public double this[int index] => _samples[index];

    public ReadOnlySpan<double> Samples => _samples;

    /// <summary>A distribution with the same value in every band.</summary>
    public static SpectralDistribution Constant(SpectralRange range, double value)
    {
        var samples = new double[range.SampleCount];
        Array.Fill(samples, value);
        return new SpectralDistribution(range, samples);
    }

    /// <summary>Samples a continuous spectral function at each band's center wavelength.</summary>
    public static SpectralDistribution FromFunction(
        SpectralRange range,
        Func<double, double> spectralFunction
    )
    {
        var samples = new double[range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = spectralFunction(range.WavelengthAtNm(i));

        return new SpectralDistribution(range, samples);
    }

    /// <summary>
    /// Upsamples an RGB triplet (linear light, each channel in [0,1]) into a full
    /// reflectance <see cref="SpectralDistribution"/> via Jakob-Hanika spectral upsampling
    /// (Jakob &amp; Hanika, EGSR 2019 — see <see cref="RgbSpectralUpsampling.Fit"/> for the
    /// per-call Gauss-Newton fit this wraps). Useful for turning RGB-authored material
    /// inputs (base colors, measured F0 tints, ...) into a per-band spectrum a spectral
    /// renderer can shade with directly.
    /// </summary>
    public static SpectralDistribution FromRgb(
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution illuminant,
        double r,
        double g,
        double b
    ) => RgbSpectralUpsampling.Fit(r, g, b, range, cmf, illuminant).ToDistribution(range);

    /// <summary>
    /// Rectangular (mid-point) quadrature: $\sum_i \text{sample}_i \cdot \Delta\lambda$. Approximates the
    /// integral, over wavelength in nm, of the continuous spectral function this
    /// distribution samples.
    /// </summary>
    public double Integrate()
    {
        var sum = 0.0;
        foreach (var s in _samples)
            sum += s;

        return sum * Range.BandWidthNm;
    }

    /// <summary>
    /// Resamples this distribution onto <paramref name="target"/> by linearly interpolating
    /// between this distribution's band centers, clamping to the edge samples for target
    /// wavelengths outside this distribution's range.
    /// </summary>
    public SpectralDistribution Resample(SpectralRange target)
    {
        var samples = new double[target.SampleCount];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = Evaluate(target.WavelengthAtNm(i));

        return new SpectralDistribution(target, samples);
    }

    private double Evaluate(double wavelengthNm)
    {
        var n = _samples.Length;
        if (n == 1)
            return _samples[0];

        var hi = 0;
        while (hi < n && Range.WavelengthAtNm(hi) < wavelengthNm)
            hi++;

        if (hi <= 0)
            return _samples[0];
        if (hi >= n)
            return _samples[n - 1];

        var lo = hi - 1;
        var wlLo = Range.WavelengthAtNm(lo);
        var wlHi = Range.WavelengthAtNm(hi);
        var t = (wavelengthNm - wlLo) / (wlHi - wlLo);
        return _samples[lo] + t * (_samples[hi] - _samples[lo]);
    }

    private void RequireSameRange(SpectralDistribution other)
    {
        if (Range != other.Range)
            throw new InvalidOperationException(
                $"Cannot combine spectral distributions on different ranges: {Range} vs {other.Range}."
            );
    }

    public static SpectralDistribution operator +(SpectralDistribution a, SpectralDistribution b)
    {
        a.RequireSameRange(b);
        var result = new double[a.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = a._samples[i] + b._samples[i];
        return new SpectralDistribution(a.Range, result);
    }

    public static SpectralDistribution operator -(SpectralDistribution a, SpectralDistribution b)
    {
        a.RequireSameRange(b);
        var result = new double[a.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = a._samples[i] - b._samples[i];
        return new SpectralDistribution(a.Range, result);
    }

    public static SpectralDistribution operator *(SpectralDistribution a, SpectralDistribution b)
    {
        a.RequireSameRange(b);
        var result = new double[a.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = a._samples[i] * b._samples[i];
        return new SpectralDistribution(a.Range, result);
    }

    public static SpectralDistribution operator *(SpectralDistribution a, double scalar)
    {
        var result = new double[a.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = a._samples[i] * scalar;
        return new SpectralDistribution(a.Range, result);
    }

    public static SpectralDistribution operator *(double scalar, SpectralDistribution a) =>
        a * scalar;

    public static SpectralDistribution operator /(SpectralDistribution a, double scalar)
    {
        var result = new double[a.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = a._samples[i] / scalar;
        return new SpectralDistribution(a.Range, result);
    }
}
