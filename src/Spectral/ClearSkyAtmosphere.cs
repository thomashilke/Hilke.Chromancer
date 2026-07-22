using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// A clear-sky radiometric atmosphere model implementing S. Hillaire's "A Scalable and
/// Production Ready Sky and Atmosphere Rendering Technique" (EGSR 2020), per spectral band
/// rather than RGB. The ground is a smooth sphere (no terrain height variation) with an
/// arbitrary Lambertian <see cref="GroundAlbedo"/>.
///
/// The public surface is entirely scalar -- height in meters plus cosine/azimuth angles,
/// never a 3D vector -- because the atmosphere plus spherical ground is azimuthally
/// symmetric about the local zenith except for the sun's own azimuth, so only the *relative*
/// view-to-sun azimuth matters. All ray marching builds its own local 3D frame internally
/// (<see cref="Vec3d"/>), invisible to callers.
///
/// Construction is cheap: the two lookup tables it depends on
/// (<see cref="TransmittanceLut"/>, <see cref="MultipleScatteringLut"/>) are built lazily,
/// on the first <see cref="Transmittance"/>/<see cref="SkyRadiance"/> call, so every
/// subsequent call is a bilinear-interpolated lookup plus a single ray march, not a
/// re-integration from scratch.
/// </summary>
public sealed class ClearSkyAtmosphere
{
    public SpectralRange Range { get; }

    /// <summary>Flat per-band Lambertian ground reflectance, in [0,1].</summary>
    public SpectralDistribution GroundAlbedo { get; }

    private const int SkyRadianceSampleCount = 64;

    private readonly SpectralDistribution _rayleighCoefficient;
    private readonly SpectralDistribution _ozoneAbsorptionAtPeak;
    private readonly Lazy<TransmittanceLut> _transmittanceLut;
    private readonly Lazy<MultipleScatteringLut> _multipleScatteringLut;

    public ClearSkyAtmosphere(SpectralRange range, SpectralDistribution? groundAlbedo = null)
    {
        Range = range;
        // Bruneton's reference default ground albedo.
        GroundAlbedo = groundAlbedo ?? SpectralDistribution.Constant(range, 0.5);
        if (GroundAlbedo.Range != range)
            throw new ArgumentException("groundAlbedo must share range.", nameof(groundAlbedo));

        _rayleighCoefficient = AtmosphereMedium.RayleighCoefficient(range);
        _ozoneAbsorptionAtPeak =
            EarthAtmosphereSpectra.OzoneCrossSection(range)
            * AtmosphereMedium.OzoneMaxNumberDensityM3;

        // Both LUTs are expensive single-threaded ray marches (the multiple-scattering
        // table alone takes several seconds at the renderer's default 32-band range) --
        // built lazily, on first Transmittance()/SkyRadiance() call, so constructing a
        // ClearSkyAtmosphere is itself cheap. Rendering.AtmosphereGpuBaker reimplements
        // this identical physics as a GLSL compute shader for the app's actual visual bake
        // path (see its doc comment); this CPU model stays the tested physical reference
        // (Spectral.Tests) and backs the one remaining cheap CPU call site,
        // DirectSunIrradiance (a single Transmittance() lookup).
        _transmittanceLut = new Lazy<TransmittanceLut>(() =>
            TransmittanceLut.Build(range, _rayleighCoefficient, _ozoneAbsorptionAtPeak)
        );
        _multipleScatteringLut = new Lazy<MultipleScatteringLut>(() =>
            MultipleScatteringLut.Build(
                range,
                _rayleighCoefficient,
                _ozoneAbsorptionAtPeak,
                GroundAlbedo,
                _transmittanceLut.Value
            )
        );
    }

    /// <summary>Earth's extraterrestrial solar spectral irradiance, resampled onto
    /// <paramref name="range"/>.</summary>
    public static SpectralDistribution SolarIrradiance(SpectralRange range) =>
        EarthAtmosphereSpectra.SolarIrradianceEtr(range);

    /// <summary>Bilinearly interpolated transmittance from (<paramref name="heightM"/>,
    /// <paramref name="cosZenith"/>) straight toward the top of the atmosphere.</summary>
    public SpectralDistribution Transmittance(double heightM, double cosZenith) =>
        _transmittanceLut.Value.Sample(heightM, cosZenith);

    /// <summary>Ground-level direct solar spectral irradiance: the extraterrestrial solar
    /// spectrum attenuated by <see cref="Transmittance"/> along the sun direction, zeroed
    /// out entirely once the sun sits below the observer's local horizon (occluded by the
    /// earth itself). <see cref="Transmittance"/>/<see cref="TransmittanceLut"/> alone
    /// can't express that: the LUT is built by clipping each grid cell's ray march at the
    /// ground (see <see cref="TransmittanceLut.Build"/>), which for a downward-pointing
    /// direction just means "a short, barely-attenuating atmosphere path to that nearby
    /// ground point" -- physically correct for *that* straight-line optical depth, but not
    /// the same thing as "the sun is blocked". <see cref="AtmosphereRayMarch.IntegrateScatteredLuminance"/>'s
    /// sky-radiance ray march already guards this per-sample via its own <c>earthShadow</c>
    /// ray-sphere test; this reproduces that exact test once, at the observer's own
    /// position, since this method has no ray march to hang a per-sample guard off of.
    /// Feeds e.g. <c>Rendering.DirectionalLight.Illuminant</c>.</summary>
    public SpectralDistribution DirectSunIrradiance(double heightM, double sunCosZenith)
    {
        var origin = new Vec3d(0.0, 0.0, heightM + AtmosphereMedium.BottomRadiusM);
        var sinSunZenith = Math.Sqrt(Math.Max(0.0, 1.0 - sunCosZenith * sunCosZenith));
        var sunDir = new Vec3d(sinSunZenith, 0.0, sunCosZenith);

        var tEarth = AtmosphereMedium.RaySphereIntersectNearest(
            origin + origin.Normalized * AtmosphereMedium.PlanetRadiusOffsetM,
            sunDir,
            AtmosphereMedium.BottomRadiusM
        );
        if (tEarth >= 0.0)
            return SpectralDistribution.Constant(Range, 0.0);

        return SolarIrradiance(Range) * Transmittance(heightM, sunCosZenith);
    }

    /// <summary>Sky radiance seen from <paramref name="heightM"/> along a ray whose angle to
    /// the local zenith has cosine <paramref name="viewCosZenith"/>, whose azimuth relative
    /// to the sun's azimuth has cosine <paramref name="sunRelativeAzimuthCos"/>, with the sun
    /// at <paramref name="sunCosZenith"/> -- single + multiple scattering, planet
    /// self-shadowing, and (if the ray hits the ground) the Lambertian ground bounce using
    /// <see cref="GroundAlbedo"/>. <paramref name="extraterrestrialSolarIrradiance"/> is the
    /// illuminant driving the integration (normally <see cref="SolarIrradiance"/>, but the
    /// ray march itself is illuminant-agnostic -- see <see cref="MultipleScatteringLut"/>'s
    /// own build, which passes a flat 1.0 illuminant).</summary>
    public Radiance SkyRadiance(
        double heightM,
        double viewCosZenith,
        double sunRelativeAzimuthCos,
        double sunCosZenith,
        SpectralDistribution extraterrestrialSolarIrradiance
    )
    {
        var origin = new Vec3d(0.0, 0.0, heightM + AtmosphereMedium.BottomRadiusM);
        var sinViewZenith = Math.Sqrt(Math.Max(0.0, 1.0 - viewCosZenith * viewCosZenith));
        var sinAzimuth = Math.Sqrt(
            Math.Max(0.0, 1.0 - sunRelativeAzimuthCos * sunRelativeAzimuthCos)
        );
        var dir = new Vec3d(
            sinViewZenith * sunRelativeAzimuthCos,
            sinViewZenith * sinAzimuth,
            viewCosZenith
        );
        var sinSunZenith = Math.Sqrt(Math.Max(0.0, 1.0 - sunCosZenith * sunCosZenith));
        var sunDir = new Vec3d(sinSunZenith, 0.0, sunCosZenith);

        var result = AtmosphereRayMarch.IntegrateScatteredLuminance(
            Range,
            _rayleighCoefficient,
            _ozoneAbsorptionAtPeak,
            GroundAlbedo,
            _transmittanceLut.Value,
            _multipleScatteringLut.Value,
            origin,
            dir,
            sunDir,
            ground: true,
            sampleCount: SkyRadianceSampleCount,
            useAnalyticPhase: true,
            globalIlluminant: extraterrestrialSolarIrradiance
        );
        return new Radiance(result.L);
    }
}
