using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// A smooth, bounded reflectance-spectrum model: sigmoid(c2*x^2 + c1*x + c0), where x is
/// the wavelength linearly remapped to [-1,1] over a <see cref="SpectralRange"/> — centered
/// rather than [0,1] so x and x^2 are (nearly) orthogonal over the band, which is what keeps
/// <see cref="RgbSpectralUpsampling"/>'s C1/C2 fit well-conditioned instead of sliding along
/// a shallow, unbounded valley. <see cref="Sigmoid"/> is the rational function from Jakob
/// &amp; Hanika, "A Low-Dimensional Function Space for Efficient Spectral Upsampling" (EGSR
/// 2019): s(v) = 0.5 + v / (2*sqrt(1+v^2)). That form is monotone, maps all of R into (0,1)
/// (so the reflectance is automatically energy-conserving with no explicit clamping), and
/// both it and its inverse are cheap closed forms — the property
/// <see cref="RgbSpectralUpsampling"/> relies on to fit (C0,C1,C2) per pixel with a handful
/// of Gauss-Newton iterations instead of needing a precomputed lookup table.
/// </summary>
public readonly struct SigmoidPolynomial : IEquatable<SigmoidPolynomial>
{
    public double C0 { get; }
    public double C1 { get; }
    public double C2 { get; }

    public SigmoidPolynomial(double c0, double c1, double c2)
    {
        C0 = c0;
        C1 = c1;
        C2 = c2;
    }

    /// <summary>The bounded sigmoid that turns an unconstrained polynomial value into a
    /// reflectance in (0,1): 0.5 + v / (2*sqrt(1+v^2)).</summary>
    public static double Sigmoid(double v) => 0.5 + v / (2.0 * Math.Sqrt(1.0 + v * v));

    /// <summary>Evaluates the reflectance at <paramref name="wavelengthNm"/>, given the
    /// <paramref name="range"/> that defines the [-1,1] normalization this polynomial was
    /// fit against.</summary>
    public double Evaluate(double wavelengthNm, SpectralRange range)
    {
        var x = 2.0 * (wavelengthNm - range.MinNm) / (range.MaxNm - range.MinNm) - 1.0;
        return Sigmoid((C2 * x + C1) * x + C0);
    }

    /// <summary>Samples this polynomial at every band center of <paramref name="range"/>,
    /// producing a full reflectance <see cref="SpectralDistribution"/>.</summary>
    public SpectralDistribution ToDistribution(SpectralRange range)
    {
        var self = this;
        return SpectralDistribution.FromFunction(
            range,
            wavelengthNm => self.Evaluate(wavelengthNm, range)
        );
    }

    public bool Equals(SigmoidPolynomial other) =>
        C0.Equals(other.C0) && C1.Equals(other.C1) && C2.Equals(other.C2);

    public override bool Equals(object? obj) => obj is SigmoidPolynomial other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(C0, C1, C2);

    public override string ToString() => $"Sigmoid({C0}, {C1}, {C2})";
}
