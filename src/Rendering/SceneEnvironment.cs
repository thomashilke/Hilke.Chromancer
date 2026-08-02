using System;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// A <see cref="Renderer.CreateEnvironment"/>-built declarative surface: what lights one
/// bound <see cref="Rendering.Scene"/> from the outside — either a physically simulated
/// clear sky (<see cref="SetClearSky"/>, backed by <see cref="ClearSkyAtmosphere"/>) or an
/// image-based environment map loaded from disk (<see cref="SetImageBasedLighting"/>),
/// never both at once. Clear sky takes only latitude and time of day —
/// <see cref="SolarPosition"/>/<see cref="AtmosphereSunController"/>'s
/// elevation/azimuth/direction math is entirely this type's own internal concern; a caller
/// never computes an angle or a <see cref="Vector3"/> to move the sun. Owns every GL-bound
/// piece that used to be wired by hand in <c>Program.OnLoad</c> for whichever mode is
/// active — <see cref="AtmosphereGpuBaker"/>, <see cref="AtmosphereSkyTexture"/> and its
/// background sky-dome <see cref="SceneEntity"/>, the sun's <see cref="DirectionalLight"/>,
/// the ambient <see cref="EnvironmentLight"/>, and the <see cref="AtmosphereSunController"/>
/// that keeps them all in sync as the sun moves — so a caller only ever describes *what*
/// environment it wants, never *how* it is baked or bound.
///
/// Built only by <see cref="Renderer"/> (internal constructor, needs a live GL
/// context/shader service only the renderer holds) via <see cref="Renderer.CreateEnvironment"/>,
/// but owned by the <see cref="Rendering.Scene"/> it is bound to, not by the renderer that
/// built it — <see cref="Renderer.CreateEnvironment"/> attaches the result to
/// <see cref="Rendering.Scene.Environment"/> before returning it, so a caller reaches this
/// through its scene (<c>scene.Environment</c>) rather than tracking a separate reference,
/// and disposes it the same way (see <see cref="Renderer.Closing"/>).
/// </summary>
public sealed class SceneEnvironment : IDisposable
{
    /// <summary>Matches the old hand-wired demo's constant: roughly Biel, Switzerland's
    /// altitude — a reasonable default observer height above sea level absent a caller
    /// preference.</summary>
    public const double DefaultObserverHeightMeters = 400.0;

    /// <summary>World-space radius of the background sky-dome sphere <see cref="SetClearSky"/>
    /// adds to the scene — large enough to enclose the whole scene (camera stays well
    /// inside it) while staying comfortably under <see cref="Camera"/>.FarPlane's default of
    /// 100 world units.</summary>
    private const float SkyDomeRadius = 40f;

    /// <summary>Matches the old hand-wired demo's tuned constant — see that code's own
    /// remarks on why 1.05 lands between "ambient ubiquity crushes auto-exposure to black"
    /// and "mirror-finish metal surfaces read as flat black" for this scene/exposure pair.</summary>
    private const double DefaultAmbientIntensity = 1.05;

    private readonly GL _gl;
    private readonly IShaderService _shaders;
    private readonly AssetManager _assets;
    private readonly string _shadersDirectory;
    private readonly Scene _scene;
    private readonly SpectralRange _range;
    private readonly ColorMatchingFunctions _cmf;
    private readonly Func<GLMesh> _unitSphereMeshProvider;

    private AtmosphereMaterial? _atmosphereMaterialFamily;
    private EnvironmentMapAssetImporter? _environmentImporter;

    private AtmosphereGpuBaker? _baker;
    private ClearSkyAtmosphere? _atmosphere;
    private AtmosphereSkyTexture? _skyTexture;
    private SceneEntity? _skyEntity;
    private DirectionalLight? _sunLight;
    private AtmosphereSunController? _sunController;
    private EnvironmentLight? _environmentLight;

    /// <summary>The sun's current world-space direction, or <see langword="null"/> when not
    /// in clear-sky mode (e.g. <see cref="SetImageBasedLighting"/> is active) — purely
    /// informational (e.g. for orienting a sun icon/lens flare). Every way to actually move
    /// the sun stays through <see cref="SetClearSky"/>, latitude and time of day only.</summary>
    public Vector3? SunDirectionWorld => _sunController?.SunDirectionWorld;

    internal SceneEnvironment(
        GL gl,
        IShaderService shaders,
        AssetManager assets,
        string shadersDirectory,
        Scene scene,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        Func<GLMesh> unitSphereMeshProvider
    )
    {
        _gl = gl;
        _shaders = shaders;
        _assets = assets;
        _shadersDirectory = shadersDirectory;
        _scene = scene;
        _range = range;
        _cmf = cmf;
        _unitSphereMeshProvider = unitSphereMeshProvider;
    }

    /// <summary>Switches to (or re-seeds) a physically simulated clear sky: a Hillaire
    /// (EGSR 2020) atmosphere lit by a sun placed from <paramref name="latitudeDegrees"/>
    /// and <paramref name="timeOfDayHours"/> alone (see <see cref="SolarPosition"/> for the
    /// equinox approximation this uses) — both the visible sky-dome background and the
    /// scene's ambient/direct lighting come from this one call. This is deliberately the
    /// only way to move the sun: no elevation/azimuth or direction-vector overload exists,
    /// so a caller (e.g. a live arrow-key handler) describes where the sun is with these
    /// two everyday quantities and nothing else — never an angle it has to derive itself.
    /// <paramref name="observerHeightMeters"/> only takes effect the first time this
    /// switches the environment into clear-sky mode; subsequent calls only move the sun.</summary>
    public void SetClearSky(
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

        if (_sunController is null)
            InitializeClearSky(sunDirectionWorld, observerHeightMeters);
        else
            _sunController.SetSunDirection(sunDirectionWorld);
    }

    /// <summary>Switches to an image-based environment map loaded from
    /// <paramref name="absoluteFilePath"/> — no procedural sky, no sun light; the scene's
    /// only illumination is this map's ambient contribution. Hot-reload-tracked, same as
    /// every other file-backed asset in the renderer.</summary>
    public void SetImageBasedLighting(string absoluteFilePath, double intensity = 1.0)
    {
        ArgumentNullException.ThrowIfNull(absoluteFilePath);

        TeardownEnvironment();

        _environmentLight = new EnvironmentLight(_gl, _assets, absoluteFilePath, _range, intensity);
        _scene.AmbientLight = _environmentLight;
    }

    private void InitializeClearSky(Vector3 sunDirectionWorld, double observerHeightMeters)
    {
        TeardownEnvironment();

        _atmosphere = new ClearSkyAtmosphere(_range);
        _baker = new AtmosphereGpuBaker(_gl, _shadersDirectory, _atmosphere);

        _skyTexture = new AtmosphereSkyTexture(
            _gl,
            _baker,
            _atmosphere,
            sunDirectionWorld,
            observerHeightMeters
        );

        _atmosphereMaterialFamily ??= new AtmosphereMaterial(_shaders);
        _skyEntity = new SceneEntity(
            _unitSphereMeshProvider(),
            new MaterialInstance<AtmosphereMaterial.Parameters>(
                _atmosphereMaterialFamily,
                new AtmosphereMaterial.Parameters(_skyTexture.Texture)
            )
        );
        _skyEntity.Transform.Scale = new Vector3(SkyDomeRadius);
        _scene.Entities.Add(_skyEntity);

        var sunCosZenith = Vector3.Dot(sunDirectionWorld, Vector3.UnitY);
        _sunLight = new DirectionalLight
        {
            DirectionWorld = sunDirectionWorld,
            Illuminant = _atmosphere.DirectSunIrradiance(observerHeightMeters, sunCosZenith),
        };
        _scene.Lights.Add(_sunLight);

        _environmentImporter ??= new EnvironmentMapAssetImporter(_gl, _range);
        var ambientImage = AtmosphereEnvironmentImage.Bake(
            _gl,
            _baker,
            _range,
            sunDirectionWorld,
            observerHeightMeters,
            _cmf
        );
        _environmentLight = new EnvironmentLight(
            _environmentImporter.BuildFromImage(ambientImage),
            DefaultAmbientIntensity
        );
        _scene.AmbientLight = _environmentLight;

        _sunController = new AtmosphereSunController(
            _gl,
            _baker,
            _atmosphere,
            _skyTexture,
            _environmentLight,
            _environmentImporter,
            _sunLight,
            _range,
            _cmf,
            observerHeightMeters,
            sunDirectionWorld
        );
    }

    private void TeardownEnvironment()
    {
        if (_skyEntity is not null)
        {
            _scene.Entities.Remove(_skyEntity);
            _skyEntity = null;
        }

        if (_sunLight is not null)
        {
            _scene.Lights.Remove(_sunLight);
            _sunLight = null;
        }

        _sunController = null;
        _atmosphere = null;

        _skyTexture?.Dispose();
        _skyTexture = null;

        _baker?.Dispose();
        _baker = null;

        _environmentLight?.Dispose();
        _environmentLight = null;

        _scene.AmbientLight = null;
    }

    /// <summary>Call once per frame (see <see cref="Renderer.Render"/>): rebakes the
    /// throttled ambient IBL term when the sun has moved since the last rebake — a no-op
    /// outside clear-sky mode or when the sun is idle. See <see cref="AtmosphereSunController.Update"/>.</summary>
    public void Update(double deltaTimeSeconds) => _sunController?.Update(deltaTimeSeconds);

    /// <summary>Releases every GL-owned resource this environment currently holds. Must run
    /// while the GL context is still alive (see <see cref="Renderer.Dispose"/>).</summary>
    public void Dispose() => TeardownEnvironment();
}
