using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// One ray-march step's participating-medium coefficients at a given altitude: separate
/// Rayleigh scattering, Mie scattering, Mie absorption, and ozone absorption terms (kept
/// apart rather than pre-summed because <see cref="ClearSkyAtmosphere"/>'s ray march applies
/// a different phase function to the Rayleigh and Mie scattering terms individually).
/// </summary>
public readonly struct MediumSample
{
    public SpectralDistribution ScatteringRayleigh { get; }
    public SpectralDistribution ScatteringMie { get; }
    public SpectralDistribution AbsorptionMie { get; }
    public SpectralDistribution AbsorptionOzone { get; }

    public MediumSample(
        SpectralDistribution scatteringRayleigh,
        SpectralDistribution scatteringMie,
        SpectralDistribution absorptionMie,
        SpectralDistribution absorptionOzone
    )
    {
        ScatteringRayleigh = scatteringRayleigh;
        ScatteringMie = scatteringMie;
        AbsorptionMie = absorptionMie;
        AbsorptionOzone = absorptionOzone;
    }

    /// <summary>Total scattering (Rayleigh + Mie) -- what a ray-march step's inscattered
    /// radiance is proportional to.</summary>
    public SpectralDistribution Scattering => ScatteringRayleigh + ScatteringMie;

    /// <summary>Total extinction (scattering + absorption, every term) -- what attenuates
    /// throughput along the ray march.</summary>
    public SpectralDistribution Extinction =>
        ScatteringRayleigh + ScatteringMie + AbsorptionMie + AbsorptionOzone;
}

/// <summary>
/// Earth's clear-sky participating medium: physical constants and the per-altitude
/// coefficient sampler + phase functions <see cref="ClearSkyAtmosphere"/>'s ray march is
/// built on. Constants ported from Eric Bruneton's reference implementation
/// (<c>github.com/ebruneton/precomputed_atmospheric_scattering</c>, <c>demo.cc</c>); the
/// ray-march machinery (phase functions, sphere intersection) ported from S. Hillaire's
/// reference implementation (<c>github.com/sebh/UnrealEngineSkyAtmosphere</c>,
/// <c>Resources/RenderSkyCommon.hlsl</c>).
/// </summary>
public static class AtmosphereMedium
{
    public const double BottomRadiusM = 6_360_000.0;
    public const double TopRadiusM = 6_420_000.0;
    public const double RayleighScaleHeightM = 8000.0;
    public const double MieScaleHeightM = 1200.0;
    public const double MiePhaseG = 0.8;

    // Ozone density is a piecewise-linear tent: ramps 0->1 over [10km,25km], then 1->0 over
    // [25km,40km] -- OzoneTentPeakHeightM is the tent's apex, OzoneTentHalfWidthM the slope.
    public const double OzoneTentPeakHeightM = 25_000.0;
    public const double OzoneTentHalfWidthM = 15_000.0;

    /// <summary>Numerical nudge of a ray-march sample point off the ground sphere before
    /// testing for planet self-shadowing, avoiding self-intersection at t=0.</summary>
    public const double PlanetRadiusOffsetM = 0.01;

    /// <summary>Bruneton's <c>demo.cc</c>: sun angular diameter 0.00935 rad, so radius = half that.</summary>
    public const double SunAngularRadiusRadians = 0.004675;

    // sigma_R(lambda_nm) = 1.24062e-6 * (lambda_nm/1000)^-4  [m^-1] -- the standard Rayleigh
    // lambda^-4 law, anchored to Bruneton's kRayleigh constant (reproduces the commonly
    // cited ~1.3558e-5 m^-1 @ 550nm reference value used by both Bruneton and Hillaire/UE).
    private const double RayleighCoefficientConstant = 1.24062e-6;

    public static double RayleighCoefficientM1(double wavelengthNm) =>
        RayleighCoefficientConstant * Math.Pow(wavelengthNm / 1000.0, -4.0);

    /// <summary>Rayleigh scattering coefficient at sea level, per band, for <paramref name="range"/>.</summary>
    public static SpectralDistribution RayleighCoefficient(SpectralRange range) =>
        SpectralDistribution.FromFunction(range, RayleighCoefficientM1);

    // Mie is wavelength-flat (Angstrom exponent = 0 in Bruneton's model): extinction from
    // the Angstrom turbidity formula (beta / scaleHeight), scattering = extinction *
    // single-scattering albedo, absorption = the remainder -- self-consistent, sole source
    // of truth (not a separately-tuned absorption constant).
    private const double MieAngstromBeta = 5.328e-3;
    private const double MieSingleScatteringAlbedo = 0.9;

    public const double MieExtinctionCoefficientM1 = MieAngstromBeta / MieScaleHeightM;
    public const double MieScatteringCoefficientM1 =
        MieExtinctionCoefficientM1 * MieSingleScatteringAlbedo;
    public const double MieAbsorptionCoefficientM1 =
        MieExtinctionCoefficientM1 - MieScatteringCoefficientM1;

    private const double DobsonUnitM2 = 2.687e20;

    /// <summary>Peak ozone number density (m^-3): 300 Dobson units spread over the tent
    /// profile's effective 15km column.</summary>
    public const double OzoneMaxNumberDensityM3 = 300.0 * DobsonUnitM2 / 15000.0;

    /// <summary>Samples every medium coefficient at <paramref name="heightM"/> above the
    /// ground sphere. <paramref name="rayleighCoefficientAtSeaLevel"/> and
    /// <paramref name="ozoneAbsorptionAtPeakDensity"/> are precomputed once per
    /// <see cref="SpectralRange"/> by the caller (<see cref="ClearSkyAtmosphere"/>) so this
    /// call is just a height-dependent scalar multiply per band.</summary>
    public static MediumSample Sample(
        SpectralRange range,
        SpectralDistribution rayleighCoefficientAtSeaLevel,
        SpectralDistribution ozoneAbsorptionAtPeakDensity,
        double heightM
    )
    {
        var densityRayleigh = Math.Exp(-heightM / RayleighScaleHeightM);
        var densityMie = Math.Exp(-heightM / MieScaleHeightM);
        var densityOzone = Math.Clamp(
            heightM < OzoneTentPeakHeightM
                ? heightM / OzoneTentHalfWidthM - 2.0 / 3.0
                : -heightM / OzoneTentHalfWidthM + 8.0 / 3.0,
            0.0,
            1.0
        );

        return new MediumSample(
            scatteringRayleigh: rayleighCoefficientAtSeaLevel * densityRayleigh,
            scatteringMie: SpectralDistribution.Constant(
                range,
                MieScatteringCoefficientM1 * densityMie
            ),
            absorptionMie: SpectralDistribution.Constant(
                range,
                MieAbsorptionCoefficientM1 * densityMie
            ),
            absorptionOzone: ozoneAbsorptionAtPeakDensity * densityOzone
        );
    }

    /// <summary>Rayleigh phase function: 3/(16*pi) * (1+mu^2), where mu is the cosine of the
    /// angle between the sun and view directions.</summary>
    public static double RayleighPhase(double mu) => 3.0 / (16.0 * Math.PI) * (1.0 + mu * mu);

    /// <summary>Cornette-Shanks Mie phase function, pre-simplified to remove the double
    /// negative present in Hillaire's HLSL source: call with
    /// <c>mu = -Vec3d.Dot(sunDirection, viewDirection)</c> (the negated sun.view dot
    /// product) to reproduce his <c>hgPhase(g, -cosTheta)</c> call site exactly.
    /// k = 3(1-g^2) / (8*pi*(2+g^2)); result = k*(1+mu^2) / (1+g^2+2*g*mu)^1.5</summary>
    public static double CornetteShanksMiePhase(double g, double mu)
    {
        var k = 3.0 * (1.0 - g * g) / (8.0 * Math.PI * (2.0 + g * g));
        return k * (1.0 + mu * mu) / Math.Pow(1.0 + g * g + 2.0 * g * mu, 1.5);
    }

    /// <summary>Nearest non-negative intersection of a ray (<paramref name="origin"/>,
    /// normalized <paramref name="direction"/>) with a sphere of <paramref name="radius"/>
    /// centered at the world origin, or -1 if the ray misses or the sphere is entirely
    /// behind it. Ported from Bruneton's <c>RaySphereIntersectNearest</c>.</summary>
    internal static double RaySphereIntersectNearest(Vec3d origin, Vec3d direction, double radius)
    {
        var b = 2.0 * direction.Dot(origin);
        var c = origin.Dot(origin) - radius * radius;
        var discriminant = b * b - 4.0 * c;
        if (discriminant < 0.0)
            return -1.0;

        var sqrtDisc = Math.Sqrt(discriminant);
        var sol0 = (-b - sqrtDisc) / 2.0;
        var sol1 = (-b + sqrtDisc) / 2.0;
        if (sol0 < 0.0 && sol1 < 0.0)
            return -1.0;
        if (sol0 < 0.0)
            return Math.Max(0.0, sol1);
        if (sol1 < 0.0)
            return Math.Max(0.0, sol0);
        return Math.Max(0.0, Math.Min(sol0, sol1));
    }
}
