using System;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// A glass's refractive index as a function of wavelength, $n(\lambda)$. Two closed-form models are
/// supported, mirroring how real optical-glass datasheets are published: the 3-term
/// Sellmeier equation (<see cref="SellmeierGlass"/>) when a manufacturer's fitted
/// coefficients are known, or the simpler 2-term Cauchy approximation
/// (<see cref="CauchyGlass"/>) when only a single nd/Abbe-number spec is available.
/// </summary>
public interface IGlassDispersion
{
    /// <summary>The real refractive index n at <paramref name="wavelengthNm"/>.</summary>
    double IndexAt(double wavelengthNm);
}

/// <summary>Reference wavelengths (nm) of the Fraunhofer d, F and C spectral lines — the
/// standard triple optical-glass catalogs quote nd/Abbe numbers against.</summary>
public static class FraunhoferLines
{
    /// <summary>Helium d-line, 587.5618 nm — the reference wavelength "nd" is quoted at.</summary>
    public const double DLineNm = 587.5618;

    /// <summary>Hydrogen F-line, 486.1327 nm.</summary>
    public const double FLineNm = 486.1327;

    /// <summary>Hydrogen C-line, 656.2725 nm.</summary>
    public const double CLineNm = 656.2725;
}

/// <summary>Shared helpers over any <see cref="IGlassDispersion"/>: sampling onto a
/// <see cref="Hilke.Chromancer.Spectral.SpectralRange"/> (the same per-band resampling
/// <see cref="Hilke.Chromancer.Spectral.ComplexIor"/> already performs for material IORs) and computing the
/// standard nd/Abbe-number pair a glass is characterized by.</summary>
public static class GlassDispersionExtensions
{
    /// <summary>Samples $n(\lambda)$ at each band center of <paramref name="range"/>, exactly the
    /// way <see cref="Hilke.Chromancer.Spectral.ComplexIor"/> resamples imported $n(\lambda)$/$k(\lambda)$ tables onto the
    /// render's wavelength bins.</summary>
    public static SpectralDistribution ToSpectralDistribution(
        this IGlassDispersion glass,
        SpectralRange range
    ) => SpectralDistribution.FromFunction(range, glass.IndexAt);

    /// <summary>Refractive index at the d-line (587.5618 nm) — the "nd" a glass catalog
    /// entry is quoted against.</summary>
    public static double IndexD(this IGlassDispersion glass) =>
        glass.IndexAt(FraunhoferLines.DLineNm);

    /// <summary>Abbe number $V_d = (n_d - 1) / (n_F - n_C)$, the standard measure of a glass's
    /// dispersion (lower $V_d$ = more dispersive).</summary>
    public static double AbbeNumber(this IGlassDispersion glass)
    {
        var nd = glass.IndexAt(FraunhoferLines.DLineNm);
        var nF = glass.IndexAt(FraunhoferLines.FLineNm);
        var nC = glass.IndexAt(FraunhoferLines.CLineNm);
        return (nd - 1.0) / (nF - nC);
    }
}

/// <summary>
/// The Sellmeier dispersion equation, $n^2 - 1 = \sum_i \dfrac{B_i\lambda^2}{\lambda^2 - C_i}$, the standard formula
/// optical-glass catalogs (Schott, Ohara, ...) publish fitted 3-term coefficients against.
/// Wavelength and the $C_i$ coefficients are in $\mu\mathrm{m}$/$\mu\mathrm{m}^2$ per the usual
/// convention; <see cref="IndexAt"/> takes nanometers to match the rest of the codebase.
/// </summary>
public readonly struct SellmeierGlass : IGlassDispersion
{
    public double B1 { get; }
    public double B2 { get; }
    public double B3 { get; }

    /// <summary>Coefficient C in $\mu\mathrm{m}^2$.</summary>
    public double C1 { get; }

    /// <summary>Coefficient C in $\mu\mathrm{m}^2$.</summary>
    public double C2 { get; }

    /// <summary>Coefficient C in $\mu\mathrm{m}^2$.</summary>
    public double C3 { get; }

    public SellmeierGlass(double b1, double b2, double b3, double c1, double c2, double c3)
    {
        B1 = b1;
        B2 = b2;
        B3 = b3;
        C1 = c1;
        C2 = c2;
        C3 = c3;
    }

    public double IndexAt(double wavelengthNm)
    {
        var lambdaUm2 = wavelengthNm * wavelengthNm * 1e-6; // (nm/1000)^2, in µm²
        var n2 =
            1.0
            + B1 * lambdaUm2 / (lambdaUm2 - C1)
            + B2 * lambdaUm2 / (lambdaUm2 - C2)
            + B3 * lambdaUm2 / (lambdaUm2 - C3);
        return Math.Sqrt(n2);
    }

    /// <summary>Schott N-BK7, the most common crown glass used in general optics, e.g.
    /// spherical singlet/doublet lenses — published nd = 1.5168, Vd = 64.17.</summary>
    public static SellmeierGlass NBk7 { get; } =
        new(1.03961212, 0.231792344, 1.01046945, 0.00600069867, 0.0200179144, 103.560653);

    /// <summary>Schott SF11, a dense flint glass — much more dispersive than N-BK7
    /// (published nd = 1.7847, Vd = 25.76) and commonly paired with it in achromatic
    /// doublets, useful as a "strong dispersion" preset for exaggerating chromatic
    /// fringing.</summary>
    public static SellmeierGlass Sf11 { get; } =
        new(1.73759695, 0.313747346, 1.89878101, 0.013188707, 0.0623068142, 155.23629);
}

/// <summary>
/// The 2-term Cauchy approximation $n(\lambda) \approx A + B/\lambda^2$, used when only a lens's nd/Abbe-number
/// spec is known rather than fitted Sellmeier coefficients. Less accurate away from the
/// visible band but adequate for a single-lens dispersion model.
/// </summary>
public readonly struct CauchyGlass : IGlassDispersion
{
    public double A { get; }

    /// <summary>Coefficient B in $\mu\mathrm{m}^2$.</summary>
    public double B { get; }

    public CauchyGlass(double a, double b)
    {
        A = a;
        B = b;
    }

    public double IndexAt(double wavelengthNm)
    {
        var lambdaUm2 = wavelengthNm * wavelengthNm * 1e-6;
        return A + B / lambdaUm2;
    }

    /// <summary>
    /// Fits the two Cauchy coefficients so the resulting curve reproduces a glass's
    /// published nd (index at the d-line) and Abbe number Vd exactly at the d/F/C lines —
    /// the standard way to turn a datasheet's single nd/Vd pair into a usable dispersion
    /// curve without fitted Sellmeier data. Derivation: $n_F - n_C = B(1/\lambda_F^2 - 1/\lambda_C^2)$, and
    /// $V_d = (n_d-1)/(n_F-n_C)$, so $B = (n_d-1) / (V_d (1/\lambda_F^2 - 1/\lambda_C^2))$; $A$ follows from
    /// $n_d = A + B/\lambda_d^2$.
    /// </summary>
    public static CauchyGlass FromNdAbbe(double nd, double abbeNumberVd)
    {
        if (abbeNumberVd <= 0.0)
            throw new ArgumentOutOfRangeException(
                nameof(abbeNumberVd),
                "Abbe number must be positive."
            );

        var invD2 = 1.0 / Square(FraunhoferLines.DLineNm * 1e-3);
        var invF2 = 1.0 / Square(FraunhoferLines.FLineNm * 1e-3);
        var invC2 = 1.0 / Square(FraunhoferLines.CLineNm * 1e-3);

        var b = (nd - 1.0) / (abbeNumberVd * (invF2 - invC2));
        var a = nd - b * invD2;
        return new CauchyGlass(a, b);
    }

    private static double Square(double x) => x * x;
}
