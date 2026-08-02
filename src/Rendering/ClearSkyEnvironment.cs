using System;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// An <see cref="IEnvironment"/> backed by a physically simulated clear sky: a Hillaire
/// (EGSR 2020) atmosphere lit by a sun placed from latitude and time of day alone (see
/// <see cref="SolarPosition"/> for the equinox approximation this uses) — built once at
/// construction from those two everyday quantities and nothing else, so a caller never
/// computes an angle or a <see cref="Vector3"/> to place the sun. See
/// <see cref="IEnvironment"/>'s own doc comment for how a caller attaches one to a
/// <see cref="Rendering.Scene"/>.
///
/// Beyond the interface, also owns <see cref="SkyEntity"/> — the visible background sky-dome
/// sphere <see cref="Rendering.Scene.Environment"/>'s setter adds to
/// <see cref="Rendering.Scene.Entities"/> automatically when this environment is attached
/// (see that property's own doc comment) — clear sky is the only <see cref="IEnvironment"/>
/// kind with a visible background; <see cref="ImageBasedEnvironment"/> renders none.
/// <see cref="SetSunPosition"/> moves the sun: it mutates
/// <see cref="Sun"/>/<see cref="AmbientLight"/>/<see cref="SkyEntity"/> in place (see
/// <see cref="AtmosphereSunController"/> for the fast-path/throttled-path split between the
/// three) — none of the three is ever replaced, so the scene's one-time attachment never
/// goes stale.
/// </summary>
public sealed class ClearSkyEnvironment : IEnvironment
{
    /// <summary>Matches the old hand-wired demo's constant: roughly Biel, Switzerland's
    /// altitude — a reasonable default observer height above sea level absent a caller
    /// preference.</summary>
    public const double DefaultObserverHeightMeters = 400.0;

    /// <summary>World-space radius of the background <see cref="SkyEntity"/> sphere — large
    /// enough to enclose the whole scene (camera stays well inside it) while staying
    /// comfortably under <see cref="Camera"/>.FarPlane's default of 100 world units.</summary>
    private const float SkyDomeRadius = 40f;

    /// <summary>Matches the old hand-wired demo's tuned constant — see that code's own
    /// remarks on why 1.05 lands between "ambient ubiquity crushes auto-exposure to black"
    /// and "mirror-finish metal surfaces read as flat black" for this scene/exposure pair.</summary>
    private const double DefaultAmbientIntensity = 1.05;

    private readonly AtmosphereGpuBaker _baker;
    private readonly AtmosphereSkyTexture _skyTexture;
    private readonly AtmosphereSunController _sunController;

    /// <summary>The background sky-dome entity — the same instance for this environment's
    /// whole lifetime; <see cref="SetSunPosition"/> rebakes its material's texture in place,
    /// it is never replaced.</summary>
    public SceneGeometry SkyEntity { get; }

    public EnvironmentLight AmbientLight { get; }

    public SunLight? Sun { get; }

    /// <summary>The sun's current world-space direction — purely informational (e.g. for
    /// orienting a sun icon/lens flare); same value as <see cref="Rendering.SunLight.DirectionWorld"/>,
    /// exposed here too since <see cref="Sun"/> is typed nullable at the
    /// <see cref="IEnvironment"/> level.</summary>
    public Vector3 SunDirectionWorld => _sunController.SunDirectionWorld;

    internal ClearSkyEnvironment(
        GL gl,
        IShaderService shaders,
        AssetManager assets,
        string shadersDirectory,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        Func<GLMesh> unitSphereMeshProvider,
        double latitudeDegrees,
        double timeOfDayHours,
        double observerHeightMeters = DefaultObserverHeightMeters
    )
    {
        var angles = SolarPosition.FromLatitudeAndTimeOfDay(latitudeDegrees, timeOfDayHours);
        var sunDirectionWorld = AtmosphereSunController.DirectionFromElevationAzimuth(
            angles.ElevationRadians,
            angles.AzimuthRadians
        );

        var atmosphere = new ClearSkyAtmosphere(range);
        _baker = new AtmosphereGpuBaker(gl, shadersDirectory, atmosphere);

        _skyTexture = new AtmosphereSkyTexture(
            gl,
            _baker,
            atmosphere,
            sunDirectionWorld,
            observerHeightMeters
        );

        var atmosphereMaterialFamily = new AtmosphereMaterial(shaders);
        SkyEntity = new SceneGeometry(
            unitSphereMeshProvider(),
            new MaterialInstance<AtmosphereMaterial.Parameters>(
                atmosphereMaterialFamily,
                new AtmosphereMaterial.Parameters(_skyTexture.Texture)
            )
        );
        SkyEntity.Transform.Scale = new Vector3(SkyDomeRadius);

        var sunCosZenith = Vector3.Dot(sunDirectionWorld, Vector3.UnitY);
        Sun = new SunLight
        {
            DirectionWorld = sunDirectionWorld,
            Illuminant = atmosphere.DirectSunIrradiance(observerHeightMeters, sunCosZenith),
        };

        var environmentImporter = new EnvironmentMapAssetImporter(gl, range);
        var ambientImage = AtmosphereEnvironmentImage.Bake(
            gl,
            _baker,
            range,
            sunDirectionWorld,
            observerHeightMeters,
            cmf
        );
        AmbientLight = new EnvironmentLight(
            environmentImporter.BuildFromImage(ambientImage),
            DefaultAmbientIntensity
        );

        _sunController = new AtmosphereSunController(
            gl,
            _baker,
            atmosphere,
            _skyTexture,
            AmbientLight,
            environmentImporter,
            Sun,
            range,
            cmf,
            observerHeightMeters,
            sunDirectionWorld
        );
    }

    /// <summary>Moves the sun to the position <paramref name="latitudeDegrees"/>/
    /// <paramref name="timeOfDayHours"/> place it at (see <see cref="SolarPosition"/>) —
    /// this is deliberately the only way to move the sun: no elevation/azimuth or
    /// direction-vector overload exists, so a caller (e.g. a live arrow-key handler)
    /// describes where the sun is with these two everyday quantities and nothing else.
    /// Mutates <see cref="Sun"/>/<see cref="AmbientLight"/>/<see cref="SkyEntity"/> in
    /// place; see <see cref="AtmosphereSunController"/> for the fast-path (sky/direct light,
    /// every call) vs. throttled-path (ambient IBL, drained by <see cref="Update"/>) split.</summary>
    public void SetSunPosition(double latitudeDegrees, double timeOfDayHours)
    {
        var angles = SolarPosition.FromLatitudeAndTimeOfDay(latitudeDegrees, timeOfDayHours);
        var sunDirectionWorld = AtmosphereSunController.DirectionFromElevationAzimuth(
            angles.ElevationRadians,
            angles.AzimuthRadians
        );

        _sunController.SetSunDirection(sunDirectionWorld);
    }

    /// <summary>Rebakes the throttled ambient IBL term when the sun has moved since the last
    /// rebake — a no-op when the sun is idle. See <see cref="AtmosphereSunController.Update"/>.</summary>
    public void Update(double deltaTimeSeconds) => _sunController.Update(deltaTimeSeconds);

    /// <summary>Releases every GL-owned resource this environment holds. Must run while the
    /// GL context is still alive (see <see cref="Renderer.Closing"/>).</summary>
    public void Dispose()
    {
        _skyTexture.Dispose();
        _baker.Dispose();
        AmbientLight.Dispose();
    }
}
