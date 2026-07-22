using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>Planck's law for an ideal blackbody radiator, using the exact SI-2019 defining
/// constants for $h$, $c$ and $k_B$.</summary>
public static class Blackbody
{
    /// <summary>Planck constant, $h$, in $\mathrm{J \cdot s}$ (exact, SI 2019).</summary>
    public const double PlanckConstant = 6.62607015e-34;

    /// <summary>Speed of light in vacuum, $c$, in $\mathrm{m/s}$ (exact, SI 2019).</summary>
    public const double SpeedOfLight = 299792458.0;

    /// <summary>Boltzmann constant, $k_B$, in $\mathrm{J/K}$ (exact, SI 2019).</summary>
    public const double BoltzmannConstant = 1.380649e-23;

    /// <summary>Wien's displacement law constant, $b$, in $\mathrm{m \cdot K}$.</summary>
    public const double WienDisplacementConstant = 2.897771955e-3;

    /// <summary>Stefan-Boltzmann constant, $\sigma$, in $\mathrm{W \cdot m^{-2} \cdot K^{-4}}$, derived from $\dfrac{2\pi^5 k_B^4}{15 h^3 c^2}$.</summary>
    public static double StefanBoltzmannConstant { get; } =
        2.0
        * Math.Pow(Math.PI, 5)
        * Math.Pow(BoltzmannConstant, 4)
        / (15.0 * Math.Pow(PlanckConstant, 3) * SpeedOfLight * SpeedOfLight);

    /// <summary>
    /// Spectral radiance of an ideal blackbody at temperature <paramref name="temperatureK"/>,
    /// evaluated at wavelength <paramref name="wavelengthNm"/> — $\mathrm{W \cdot sr^{-1} \cdot m^{-2} \cdot nm^{-1}}$.
    /// </summary>
    public static double SpectralRadiance(double wavelengthNm, double temperatureK)
    {
        if (wavelengthNm <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(wavelengthNm));
        if (temperatureK <= 0.0)
            throw new ArgumentOutOfRangeException(nameof(temperatureK));

        var wavelengthM = wavelengthNm * 1e-9;
        var exponent =
            PlanckConstant * SpeedOfLight / (wavelengthM * BoltzmannConstant * temperatureK);

        // exp(x) overflows double for x >~ 709; the occupation number is negligible there anyway.
        if (exponent > 700.0)
            return 0.0;

        var radiancePerMeter =
            2.0
            * PlanckConstant
            * SpeedOfLight
            * SpeedOfLight
            / (Math.Pow(wavelengthM, 5) * (Math.Exp(exponent) - 1.0));

        // Convert spectral density from per-meter to per-nanometer (1 m = 1e9 nm).
        return radiancePerMeter * 1e-9;
    }

    /// <summary>Lambertian spectral radiant exitance, $M(\lambda) = \pi L(\lambda)$ — $\mathrm{W \cdot m^{-2} \cdot nm^{-1}}$.</summary>
    public static double SpectralExitance(double wavelengthNm, double temperatureK) =>
        Math.PI * SpectralRadiance(wavelengthNm, temperatureK);

    /// <summary>Wien's displacement law: the wavelength, in nm, at which spectral radiance
    /// peaks for a blackbody at <paramref name="temperatureK"/>.</summary>
    public static double PeakWavelengthNm(double temperatureK) =>
        WienDisplacementConstant / temperatureK * 1e9;

    /// <summary>Total radiant exitance across all wavelengths, $M = \sigma T^4$ — $\mathrm{W \cdot m^{-2}}$.</summary>
    public static double TotalExitance(double temperatureK) =>
        StefanBoltzmannConstant * Math.Pow(temperatureK, 4);

    /// <summary>Spectral radiance of a blackbody sampled onto a <see cref="SpectralRange"/>,
    /// exposed as a physically-tagged <see cref="Radiance"/> value.</summary>
    public static Radiance ToRadiance(SpectralRange range, double temperatureK) =>
        new(SpectralDistribution.FromFunction(range, wl => SpectralRadiance(wl, temperatureK)));
}
