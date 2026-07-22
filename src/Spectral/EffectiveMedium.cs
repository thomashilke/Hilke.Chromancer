using System;
using System.Numerics;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Bruggeman effective-medium approximation (EMA) for a two-phase isotropic composite —
/// e.g. a hard conductive phase embedded in a metal binder, as in a cemented carbide or
/// the carbide-forming alloying content of a tool steel. Solves the standard implicit
/// Bruggeman mixing rule
/// $\dfrac{f_1(\varepsilon_1-\varepsilon_{\text{eff}})}{\varepsilon_1+2\varepsilon_{\text{eff}}} + \dfrac{f_2(\varepsilon_2-\varepsilon_{\text{eff}})}{\varepsilon_2+2\varepsilon_{\text{eff}}} = 0$
/// for the composite's effective permittivity $\varepsilon_{\text{eff}}$, then converts back to $n(\lambda) + i k(\lambda)$.
/// This is the self-consistent EMA (unlike Maxwell-Garnett, it treats both phases
/// symmetrically), the appropriate choice when neither phase is a dilute inclusion in the
/// other — e.g. a binder phase occupying 10-20% by volume, not a few percent.
/// </summary>
public static class EffectiveMedium
{
    /// <summary>
    /// Blends two complex IORs sampled on the same <see cref="SpectralRange"/>, band by
    /// band, where <paramref name="volumeFraction1"/> is <paramref name="phase1"/>'s
    /// volume fraction (<paramref name="phase2"/>'s is <c>1 - volumeFraction1</c>).
    /// </summary>
    public static ComplexIor Bruggeman(ComplexIor phase1, ComplexIor phase2, double volumeFraction1)
    {
        if (phase1.Range != phase2.Range)
            throw new ArgumentException("phase1 and phase2 must share the same SpectralRange.");
        if (volumeFraction1 is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(
                nameof(volumeFraction1),
                "volumeFraction1 must be in [0, 1]."
            );

        var range = phase1.Range;
        var n = new double[range.SampleCount];
        var k = new double[range.SampleCount];
        var f1 = volumeFraction1;
        var f2 = 1.0 - volumeFraction1;

        for (var i = 0; i < range.SampleCount; i++)
        {
            var eps1 = phase1[i] * phase1[i];
            var eps2 = phase2[i] * phase2[i];
            var effective = Complex.Sqrt(SolveBruggeman(eps1, eps2, f1, f2));
            n[i] = effective.Real;
            k[i] = effective.Imaginary;
        }

        return new ComplexIor(
            new SpectralDistribution(range, n),
            new SpectralDistribution(range, k)
        );
    }

    /// <summary>
    /// Closed-form root of the two-phase Bruggeman quadratic
    /// $2\varepsilon_{\text{eff}}^2 - \left[(3f_1-1)\varepsilon_1 + (3f_2-1)\varepsilon_2\right] \varepsilon_{\text{eff}} - \varepsilon_1\varepsilon_2 = 0$ (the standard symmetric
    /// two-component EMA solution, e.g. Aspnes 1982), selecting the physically valid
    /// (passive, $\operatorname{Im}(\varepsilon) \geq 0$) root of the two candidates.
    /// </summary>
    private static Complex SolveBruggeman(Complex eps1, Complex eps2, double f1, double f2)
    {
        var b = (3.0 * f1 - 1.0) * eps1 + (3.0 * f2 - 1.0) * eps2;
        var discriminant = Complex.Sqrt(b * b + 8.0 * eps1 * eps2);

        var root1 = (b + discriminant) / 4.0;
        var root2 = (b - discriminant) / 4.0;

        return root1.Imaginary >= root2.Imaginary ? root1 : root2;
    }
}
