using System;
using System.Numerics;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Unpolarized Fresnel reflectance from the generalized complex-index formulation, valid
/// for both dielectrics (k = 0) and conductors (k &gt; 0) at any angle of incidence. Total
/// internal reflection falls out of the formula automatically: when the transmitted angle
/// would be complex (evanescent), |r| = 1 with no special-casing needed.
/// </summary>
public static class Fresnel
{
    /// <summary>
    /// Unpolarized reflectance at the interface between a real-IOR incident medium
    /// (<paramref name="n1"/>) and a possibly-absorbing medium (<paramref name="n2"/>), for
    /// a ray arriving at <paramref name="cosThetaI"/> = cos(angle of incidence) from the
    /// surface normal, 0 &lt;= cosThetaI &lt;= 1.
    /// </summary>
    public static double Reflectance(double n1, Complex n2, double cosThetaI)
    {
        if (cosThetaI is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(
                nameof(cosThetaI),
                "cosThetaI must be in [0, 1]."
            );

        var sinThetaI = Math.Sqrt(Math.Max(0.0, 1.0 - cosThetaI * cosThetaI));
        var sinThetaT = n1 / n2 * sinThetaI;
        var cosThetaT = Complex.Sqrt(1.0 - sinThetaT * sinThetaT);

        var n1CosI = n1 * cosThetaI;
        var n2CosT = n2 * cosThetaT;
        var n2CosI = n2 * cosThetaI;
        var n1CosT = n1 * cosThetaT;

        var rs = (n1CosI - n2CosT) / (n1CosI + n2CosT);
        var rp = (n2CosI - n1CosT) / (n2CosI + n1CosT);

        return 0.5 * (rs.Magnitude * rs.Magnitude + rp.Magnitude * rp.Magnitude);
    }

    /// <summary>Reflectance at a lossless dielectric interface (real IORs on both sides).</summary>
    public static double Dielectric(double n1, double n2, double cosThetaI) =>
        Reflectance(n1, new Complex(n2, 0.0), cosThetaI);

    /// <summary>Reflectance at a conductor (or any absorbing medium) interface.</summary>
    public static double Conductor(double n1, Complex n2, double cosThetaI) =>
        Reflectance(n1, n2, cosThetaI);

    /// <summary>
    /// Evaluates <see cref="Reflectance"/> per wavelength band against a spectral complex
    /// IOR, producing a spectral (unitless, [0,1]) reflectance distribution.
    /// </summary>
    public static SpectralDistribution Spectral(double n1, ComplexIor n2, double cosThetaI)
    {
        var range = n2.Range;
        var samples = new double[range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = Reflectance(n1, n2[i], cosThetaI);

        return new SpectralDistribution(range, samples);
    }
}
