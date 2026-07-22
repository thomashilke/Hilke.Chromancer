namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Spectral radiance, $L(\lambda)$: radiant power per unit wavelength, per unit projected area,
/// per unit solid angle — $\mathrm{W \cdot sr^{-1} \cdot m^{-2} \cdot nm^{-1}}$. This is what a camera ray ultimately measures,
/// and what a BRDF (unitless, $\mathrm{sr^{-1}}$) maps <see cref="Irradiance"/> into. There is
/// deliberately no operator combining a <see cref="Radiance"/> with an
/// <see cref="Irradiance"/> — mixing the two units is a compile error, not a runtime one.
/// </summary>
public readonly struct Radiance
{
    public SpectralDistribution Value { get; }

    public Radiance(SpectralDistribution value) => Value = value;

    public static Radiance Zero(SpectralRange range) =>
        new(SpectralDistribution.Constant(range, 0.0));

    /// <summary>Integrates this spectral radiance against <paramref name="cmf"/> into CIE
    /// XYZ ($\mathrm{W \cdot sr^{-1} \cdot m^{-2}}$) — the only place a "radiance" quantity becomes a "color" quantity.</summary>
    public CieXyz ToCieXyz(ColorMatchingFunctions cmf) => cmf.Integrate(Value);

    public static Radiance operator +(Radiance a, Radiance b) => new(a.Value + b.Value);

    public static Radiance operator -(Radiance a, Radiance b) => new(a.Value - b.Value);

    public static Radiance operator *(Radiance a, double scalar) => new(a.Value * scalar);

    public static Radiance operator *(double scalar, Radiance a) => a * scalar;

    public static Radiance operator /(Radiance a, double scalar) => new(a.Value / scalar);
}
