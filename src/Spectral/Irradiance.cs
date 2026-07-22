namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Spectral irradiance, $E(\lambda)$: radiant power per unit wavelength, per unit area, incident
/// on a surface — $\mathrm{W \cdot m^{-2} \cdot nm^{-1}}$. Like <see cref="Radiance"/>, this type deliberately defines
/// no arithmetic with other physical units.
/// </summary>
public readonly struct Irradiance
{
    public SpectralDistribution Value { get; }

    public Irradiance(SpectralDistribution value) => Value = value;

    public static Irradiance Zero(SpectralRange range) =>
        new(SpectralDistribution.Constant(range, 0.0));

    /// <summary>Integrates this spectral irradiance against <paramref name="cmf"/> into CIE XYZ ($\mathrm{W \cdot m^{-2}}$).</summary>
    public CieXyz ToCieXyz(ColorMatchingFunctions cmf) => cmf.Integrate(Value);

    /// <summary>Total radiant flux (W) incident on a flat area of <paramref name="areaM2"/>
    /// $\mathrm{m}^2$ uniformly illuminated at this irradiance.</summary>
    public RadiantFlux ToRadiantFlux(double areaM2) => new(Value.Integrate() * areaM2);

    public static Irradiance operator +(Irradiance a, Irradiance b) => new(a.Value + b.Value);

    public static Irradiance operator -(Irradiance a, Irradiance b) => new(a.Value - b.Value);

    public static Irradiance operator *(Irradiance a, double scalar) => new(a.Value * scalar);

    public static Irradiance operator *(double scalar, Irradiance a) => a * scalar;

    public static Irradiance operator /(Irradiance a, double scalar) => new(a.Value / scalar);
}
