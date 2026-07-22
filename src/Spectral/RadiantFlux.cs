using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Total radiant power, $\Phi$, in watts — the wavelength integral of a spectral flux density
/// ($\mathrm{W \cdot nm^{-1}}$), or of an <see cref="Irradiance"/> over an illuminated area. Unlike
/// <see cref="Radiance"/>/<see cref="Irradiance"/>, this is not itself spectral: it is
/// what you get after every wavelength has already been summed over.
/// </summary>
public readonly struct RadiantFlux : IEquatable<RadiantFlux>
{
    public double Watts { get; }

    public RadiantFlux(double watts) => Watts = watts;

    public static RadiantFlux Zero { get; } = new(0.0);

    /// <summary>Integrates a spectral flux density ($\mathrm{W \cdot nm^{-1}}$) over wavelength into total watts.</summary>
    public static RadiantFlux FromSpectralFluxDensity(SpectralDistribution fluxDensity) =>
        new(fluxDensity.Integrate());

    public static RadiantFlux operator +(RadiantFlux a, RadiantFlux b) => new(a.Watts + b.Watts);

    public static RadiantFlux operator -(RadiantFlux a, RadiantFlux b) => new(a.Watts - b.Watts);

    public static RadiantFlux operator *(RadiantFlux a, double scalar) => new(a.Watts * scalar);

    public static RadiantFlux operator *(double scalar, RadiantFlux a) => a * scalar;

    public bool Equals(RadiantFlux other) => Watts.Equals(other.Watts);

    public override bool Equals(object? obj) => obj is RadiantFlux other && Equals(other);

    public override int GetHashCode() => Watts.GetHashCode();

    public override string ToString() => $"{Watts} W";
}
