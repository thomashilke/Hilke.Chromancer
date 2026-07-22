using System;
using System.Numerics;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Complex index of refraction, $\tilde{n}(\lambda) = n(\lambda) + i k(\lambda)$, sampled on a <see cref="SpectralRange"/>.
/// The real part $n$ governs phase velocity/refraction, the imaginary part $k$ (the extinction
/// coefficient) governs absorption; $k = 0$ everywhere models a lossless dielectric. Drives
/// <see cref="Fresnel"/> reflectance for both dielectrics and conductors.
/// </summary>
public readonly struct ComplexIor
{
    private readonly Complex[] _samples;

    public SpectralRange Range { get; }

    public ComplexIor(SpectralDistribution n, SpectralDistribution k)
    {
        if (n.Range != k.Range)
            throw new ArgumentException("n and k must share the same SpectralRange.");

        Range = n.Range;
        var samples = new Complex[Range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = new Complex(n[i], k[i]);

        _samples = samples;
    }

    private ComplexIor(SpectralRange range, Complex[] samples)
    {
        Range = range;
        _samples = samples;
    }

    public Complex this[int index] => _samples[index];

    /// <summary>A lossless dielectric with a constant (wavelength-independent) real IOR.</summary>
    public static ComplexIor Dielectric(SpectralRange range, double n) =>
        new(range, CreateConstant(range, new Complex(n, 0.0)));

    /// <summary>A constant (wavelength-independent) complex IOR — useful for quick
    /// conductor tests before real tabulated $n(\lambda)$/$k(\lambda)$ data is wired up.</summary>
    public static ComplexIor Constant(SpectralRange range, double n, double k) =>
        new(range, CreateConstant(range, new Complex(n, k)));

    private static Complex[] CreateConstant(SpectralRange range, Complex value)
    {
        var samples = new Complex[range.SampleCount];
        Array.Fill(samples, value);
        return samples;
    }
}
