using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Hilke.Chromancer.XInput2Input;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;

namespace Hilke.Chromancer.App;

public class Program
{
    private static RenderHost? _renderHost;
    private static XInput2InputContext? _input;
    private static AssetManager? _assets;
    private static ShaderService? _shaderService;
    private static AtmosphereGpuBaker? _atmosphereGpuBaker;
    private static EnvironmentLight? _environmentLight;
    private static AtmosphereSkyTexture? _atmosphereSkyTexture;
    private static AtmosphereSunController? _sunController;
    private static TurntableCameraController? _cameraController;
    private static readonly HashSet<int> _keysDown = new();
    private static double _sunAzimuthRadians;
    private static double _sunElevationRadians;

    // Arrow-key sun control: Left/Right sweep azimuth, Up/Down sweep elevation, held-key
    // rates rather than per-press steps (see the Window.Update handler in OnLoad). Keyed by
    // raw X11 keycode (the KeyDown/KeyUp event's int scancode argument), not Silk.NET's Key
    // enum: XInput2InputContext.HandleKeyboardEvent does `(Key)devEvent->detail` -- a bare
    // cast of the X11 hardware keycode, not a keysym-mapped value -- so e.g. the Down arrow
    // (X11/evdev keycode 116) never actually equals Key.Down (a different, GLFW-derived
    // numeric value); relying on the Key enum here would silently never fire. Fixing that
    // mapping is a separate, pre-existing XInput2Input concern (would need an XKeycodeToKeysym
    // P/Invoke plus a full keysym table) -- out of scope for sun control, which only needs
    // these four keys. Values below are the standard X11 "evdev" XKB keycode set (X11
    // keycode = Linux evdev keycode + 8), confirmed against this app's own event log.
    private const int ArrowLeftKeycode = 113;
    private const int ArrowRightKeycode = 114;
    private const int ArrowUpKeycode = 111;
    private const int ArrowDownKeycode = 116;

    // Elevation is clamped shy of the exact poles -- not for numerical safety (the
    // atmosphere ray march handles cosZenith = +-1 fine) but because ComputeViewParameters'
    // azimuth becomes genuinely undefined there, so a held Up/Down at the pole would keep
    // accumulating an azimuth the sky texture can no longer express.
    private const double SunAzimuthRadiansPerSecond = Math.PI / 6.0; // 30 deg/s
    private const double SunElevationRadiansPerSecond = Math.PI / 8.0; // 22.5 deg/s
    private const double MinSunElevationRadians = -1.55; // ~-88.8 deg
    private const double MaxSunElevationRadians = 1.55; // ~88.8 deg

    public static void Main(string[] args)
    {
        Silk.NET.Input.Sdl.SdlInput.RegisterPlatform();
        Silk.NET.Input.Sdl.SdlInput.Use();

        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(800, 600),
            Title = "My first Silk.NET applicatione",
        };

        var pipeline = new RenderPipeline(
            new IRenderPass[] { new ClearScreenPass(new Vector4(0.1f, 0.1f, 0.15f, 1f)) }
        );

        _renderHost = new RenderHost(options, pipeline);
        _renderHost.Loaded += OnLoad;
        _renderHost.Closing += OnClosing;

        _renderHost.Run();

        _renderHost.Dispose();
    }

    /// <summary>Fires while the window is about to close but the GL context is still
    /// alive — releases the GL-owned resources <see cref="OnLoad"/> created outside the
    /// pipeline (the pipeline's own passes are disposed by <see cref="Hilke.Chromancer.Rendering.RenderHost"/>
    /// itself at the same point). Disposing these after <see cref="RenderHost.Run"/>
    /// returns is too late: by then the native context is already torn down.</summary>
    private static void OnClosing()
    {
        _shaderService?.Dispose();
        _atmosphereGpuBaker?.Dispose();
        _environmentLight?.Dispose();
        _atmosphereSkyTexture?.Dispose();
    }

    private static void OnLoad()
    {
        var gl = _renderHost!.Gl!;

        _assets = new AssetManager();
        _assets.AssetReloaded += path => Console.WriteLine($"[hot-reload] reloaded: {path}");
        _assets.AssetReloadFailed += (path, ex) =>
            Console.WriteLine($"[hot-reload] FAILED to reload {path}:\n{ex.Message}");

        var shadersDir = Path.Combine(FindRepoRoot(), "assets", "shaders");
        _shaderService = new ShaderService(gl, _assets, shadersDir);

        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var reflectance = SpectralDistribution.Constant(range, 0.6);

        // Physically-based clear-sky model (S. Hillaire, EGSR 2020) driving both the
        // background sky sphere and the sun's own spectral illuminant -- see
        // Spectral.ClearSkyAtmosphere. Computed early (before the auto-exposure metering
        // below) so exposure can be metered against the same absolute-radiometric
        // illuminant that actually lights the scene, not the unrelated D65 reference
        // (kept for goldReflectance's spectral-upsampling fit below, a colorimetric
        // convention unrelated to actual scene lighting).
        const double observerHeightM = 400.0; // approx Biel altitude
        var sunDirectionWorld = Vector3.Normalize(new Vector3(0.4f, 0.6f, 1f));
        // Elevation/azimuth mirror sunDirectionWorld exactly (AtmosphereSunController.
        // DirectionFromElevationAzimuth is Vector3-Normalize(0.4,0.6,1)'s exact inverse), so
        // the first frame is pixel-identical to before arrow-key control existed -- these two
        // angles then become the live state the Window.Update handler below steers.
        _sunElevationRadians = Math.Asin(Math.Clamp(sunDirectionWorld.Y, -1.0, 1.0));
        _sunAzimuthRadians = Math.Atan2(sunDirectionWorld.X, sunDirectionWorld.Z);
        var atmosphere = new ClearSkyAtmosphere(range);
        // Reimplements ClearSkyAtmosphere's ray march as a GLSL compute shader -- see
        // AtmosphereGpuBaker's doc comment. Built once, shared by AtmosphereEnvironmentImage
        // and AtmosphereSkyTexture below (both bake against the same atmosphere/sun).
        _atmosphereGpuBaker = new AtmosphereGpuBaker(gl, shadersDir, atmosphere);
        var sunCosZenith = Vector3.Dot(sunDirectionWorld, Vector3.UnitY);
        var sunIlluminant = atmosphere.DirectSunIrradiance(observerHeightM, sunCosZenith);

        // Auto-exposure: pick the exposure that maps the sphere's brightest possible point
        // (cosTheta = 1, facing the light head-on) to sensor irradiance/luminance 1 --
        // reuses the exact same per-band Lambertian formula the fragment shader evaluates
        // per pixel. The lens's aperture (f/2.8 below) is a physical light-gathering factor
        // independent of "exposure" (see ThinLensCamera.ApertureIrradianceFactor/
        // SensorExposureGain) -- metering must account for it, exactly like a real camera's
        // TTL exposure meter picks a shutter/ISO combination that compensates for whatever
        // aperture is set, not one that assumes radiance passes straight through unscaled.
        const double fNumber = 2.8;
        var apertureIrradianceFactor = ThinLensCamera.ApertureIrradianceFactorForFNumber(fNumber);
        var maxRadianceXyz = SpectralLambertianShading.Shade(sunIlluminant, reflectance, 1.0, cmf);
        var exposure =
            maxRadianceXyz.Y > 0.0 ? 1.0 / (maxRadianceXyz.Y * apertureIrradianceFactor) : 1.0;

        var lens = new ThinLensCamera(
            focalLengthMm: 50.0,
            fNumber: fNumber,
            dispersion: SellmeierGlass.NBk7,
            sensorSensitivity: 1.0,
            // Subtle photon shot-noise "grain" so the sensor model isn't a perfect,
            // physically-unrealistic light meter -- small enough not to swamp the scene at
            // the exposure levels this demo runs at (see ThinLensCamera.SensorNoiseAmount).
            sensorNoiseAmount: 0.01,
            exposure: exposure,
            // Generous bounds around the static calibration above (which now only serves
            // as AutoExposure's starting point, not the final word) -- wide enough to
            // adapt to a genuinely different scene brightness, narrow enough that a
            // metering glitch (e.g. an all-black first frame before the sky is visible)
            // can't send exposure to zero or infinity.
            minExposure: exposure * 0.01,
            maxExposure: exposure * 100.0,
            toneMapper: ToneMapOperator.Aces
        );
        var sceneCamera = new Camera(lens);

        // Auto-exposure: continuously meters the actually-rendered frame (see
        // AutoExposurePass/AutoExposure) and steers Camera.Lens.Exposure so the frame's
        // average luminance settles at 0.18 (18% middle gray, the standard photographic
        // reflected-light-meter target) once exposed -- replacing the one-shot static
        // `exposure` calculation above as the actual, continuously-adapting exposure the
        // resolve pass uses; that calculation now only seeds the lens's starting value and
        // the min/max bounds around it. PI, not PID: derivative gain is 0 -- the "error"
        // fed to the controller is recomputed from the exposure the controller itself just
        // set, so differentiating it measures the controller's own last correction, not an
        // independent rate of change, and injects a destabilizing "derivative kick"
        // (verified experimentally: a nonzero Kd here caused persistent oscillation instead
        // of convergence). Output is clamped to +/-0.5 stops per frame so a several-stop
        // startup gap corrects smoothly over many frames rather than snapping in one.
        var autoExposurePid = new PidController(
            proportionalGain: 0.03,
            integralGain: 0.005,
            derivativeGain: 0.0,
            outputMin: -0.5,
            outputMax: 0.5
        );
        var autoExposure = new AutoExposure(autoExposurePid, targetLuminance: 0.18 * 1.5);

        // The camera used to sit at a fixed distance under an arbitrary fixed 45° FOV
        // (pre camera-lens-FOV refactor); FieldOfViewYRadians is now derived from the lens
        // (a 50mm lens on a 24mm sensor gives ~27°, narrower than that old default), so keep
        // the sphere at roughly its previous on-screen size by scaling distance by the same
        // tan(halfFov) ratio the GL perspective projection itself uses to map object size to
        // NDC (y_ndc = y / d / tan(halfFov) -- same distance/size relationship, different FOV).
        const float previousFieldOfViewYRadians = MathF.PI / 4f;
        const float previousCameraDistance = 3f;
        var cameraDistance =
            previousCameraDistance
            * MathF.Tan(previousFieldOfViewYRadians * 0.5f)
            / MathF.Tan(sceneCamera.FieldOfViewYRadians * 0.5f);

        // Focus the lens on the main sphere's center -- the same distanceWorld the
        // turntable controller below places the camera at. CameraOpticsPass's bokeh stage
        // then blurs anything farther out of that focus plane, most visibly the distant
        // atmosphere sky sphere (skyEntity, radius 40) in the background.
        sceneCamera.Lens = sceneCamera.Lens.WithDepthOfField(
            new DepthOfField(focusDistanceMm: sceneCamera.WorldUnitsToMillimeters(cameraDistance))
        );
        // Turntable camera controller: left-drag orbits, right-drag pans, scroll zooms
        // (see TurntableCameraController's doc comment) -- replaces what used to be a
        // fixed Transform.Position assignment; distance/azimuth/elevation below match that
        // old fixed placement exactly (origin-facing camera on +Z), so the first frame is
        // unchanged.
        _cameraController = new TurntableCameraController(
            sceneCamera,
            target: Vector3.Zero,
            distanceWorld: cameraDistance
        );

        var (sphereVertices, sphereIndices) = SphereMeshGenerator.Create();
        var sphereMesh = new GLMesh(gl, sphereVertices, sphereIndices);

        var lambertianFamily = new LambertianMaterial(_shaderService);
        var scene = new Scene(range);
        var sphereEntity = new SceneEntity(
            sphereMesh,
            new MaterialInstance<LambertianMaterial.Parameters>(
                lambertianFamily,
                new LambertianMaterial.Parameters(reflectance)
            )
        );
        scene.Entities.Add(sphereEntity);

        // Gold's measured normal-incidence reflectance (F0), linear light -- the widely
        // cited RGB approximation from Real-Time Rendering 4th ed.'s metal F0 table.
        // Jakob-Hanika-upsampled into a full spectrum so the metallic sphere's specular
        // tint is driven by an actual per-band reflectance rather than a flat constant.
        var goldReflectance = SpectralDistribution.FromRgb(
            range,
            cmf,
            illuminant,
            r: 1.000,
            g: 0.766,
            b: 0.336
        );

        var metallicRoughnessFamily = new MetallicRoughnessMaterial(_shaderService);

        var meshAssetImporter = new MeshAssetImporter(gl);
        var meshesDir = Path.Combine(FindRepoRoot(), "assets", "meshes");
        var toolMesh = _assets.Load<GLMesh>(Path.Combine(meshesDir, "tool.stl"), meshAssetImporter);

        scene.Entities.Add(
            new SceneEntity(
                toolMesh.Value,
                new MaterialInstance<MetallicRoughnessMaterial.Parameters>(
                    metallicRoughnessFamily,
                    new MetallicRoughnessMaterial.Parameters(
                        goldReflectance,
                        Metallic: 1.0,
                        Roughness: 0.2
                    )
                )
            )
            {
                Transform = new Transform() { Scale = new Vector3(0.05f, 0.05f, 0.05f) },
            }
        );

        var metallicEntity = new SceneEntity(
            sphereMesh,
            new MaterialInstance<MetallicRoughnessMaterial.Parameters>(
                metallicRoughnessFamily,
                new MetallicRoughnessMaterial.Parameters(
                    goldReflectance,
                    Metallic: 1.0,
                    Roughness: 0.2
                )
            )
        );
        metallicEntity.Transform.Position = new Vector3(1.2f, 0f, 0f);
        metallicEntity.Transform.Scale = new Vector3(0.4f);
        scene.Entities.Add(metallicEntity);

        var orenNayarEntity = new SceneEntity(
            sphereMesh,
            new MaterialInstance<MetallicRoughnessMaterial.Parameters>(
                metallicRoughnessFamily,
                new MetallicRoughnessMaterial.Parameters(
                    reflectance,
                    Metallic: 0.0,
                    Roughness: 0.9,
                    Facets: MicrofacetReflectanceType.Lambertian
                )
            )
        );
        orenNayarEntity.Transform.Position = new Vector3(-1.2f, 0f, 0f);
        orenNayarEntity.Transform.Scale = new Vector3(0.4f);
        scene.Entities.Add(orenNayarEntity);

        var atmosphereEnvironmentImage = AtmosphereEnvironmentImage.Bake(
            gl,
            _atmosphereGpuBaker,
            range,
            sunDirectionWorld,
            observerHeightM,
            cmf
        );
        var environmentMapImporter = new EnvironmentMapAssetImporter(gl, range);
        var atmosphereEnvironmentTextures = environmentMapImporter.BuildFromImage(
            atmosphereEnvironmentImage
        );
        // Genuine, un-exposed physical radiance (see AtmosphereEnvironmentImage's doc
        // comment) -- unlike the old tonemapped-then-refit bake, ambient sky/mirror
        // reflections now carry the sky's actual dynamic range, which the auto-exposure
        // pass's log-average metering is highly sensitive to: raw ambient light reaches
        // every visible surface (unlike a single directional light, which leaves most of a
        // convex object's surface at literal zero), so even a physically modest ambient
        // term pulls the metered geometric mean up by an order of magnitude once it stops
        // being zero almost everywhere -- and the mirror-finish gold sphere/tool
        // (Metallic: 1.0, Roughness: 0.0) have no OTHER light source at all (a metal's
        // diffuse term is zero), so intensity can't simply be driven to near-zero to tame
        // that metering sensitivity either, or they read as flat black. Empirically tuned
        // (same spirit as the old studio_env.png's intensity: 6.0, and this constant's own
        // predecessors 0.08 then 0.01, back before RgbSpectralUpsampling
        // .ReferenceIlluminantPerBand existed -- reconstructing an environment texel now
        // divides by ~105x more than that unweighted reconstruction did, so this constant
        // is rescaled by that same factor from 0.01) against this scene/exposure pair to
        // land between those two failure modes: the sky and the sun-shadowed side of the
        // Lambertian sphere stay visible instead of crushing to black under auto-exposure,
        // and the metallic sphere/tool still show real reflected color instead of going
        // black themselves.
        _environmentLight = new EnvironmentLight(atmosphereEnvironmentTextures, intensity: 1.05);
        scene.Environment = _environmentLight;

        // A large sphere enclosing the whole scene (camera stays well inside it, radius
        // chosen with margin under Camera.FarPlane's default of 100 world units) that
        // renders the baked ClearSkyAtmosphere directly as the visible background, reusing
        // the same unit sphere mesh other entities use -- see AtmosphereMaterial's doc
        // comment.
        _atmosphereSkyTexture = new AtmosphereSkyTexture(
            gl,
            _atmosphereGpuBaker,
            atmosphere,
            sunDirectionWorld,
            observerHeightM
        );
        var atmosphereMaterialFamily = new AtmosphereMaterial(_shaderService);
        var skyEntity = new SceneEntity(
            sphereMesh,
            new MaterialInstance<AtmosphereMaterial.Parameters>(
                atmosphereMaterialFamily,
                new AtmosphereMaterial.Parameters(_atmosphereSkyTexture.Texture)
            )
        );
        skyEntity.Transform.Scale = new Vector3(40f);
        scene.Entities.Add(skyEntity);
        var sunLight = new DirectionalLight
        {
            DirectionWorld = sunDirectionWorld,
            Illuminant = sunIlluminant,
        };
        scene.Lights.Add(sunLight);

        // Ties the sky-dome texture, sunLight, and the ambient EnvironmentLight to one live
        // sun direction -- see AtmosphereSunController's doc comment for the fast-path
        // (sky/direct-light, every frame) vs. throttled (ambient IBL) cost split.
        // initialSunDirectionWorld == sunDirectionWorld: every consumer above was already
        // baked against it, so this doesn't redundantly rebake at startup.
        _sunController = new AtmosphereSunController(
            gl,
            _atmosphereGpuBaker,
            atmosphere,
            _atmosphereSkyTexture,
            _environmentLight,
            environmentMapImporter,
            sunLight,
            range,
            cmf,
            observerHeightM,
            sunDirectionWorld
        );

        var viewport = new Viewport(
            0,
            0,
            _renderHost.Window.FramebufferSize.X,
            _renderHost.Window.FramebufferSize.Y
        );
        var view = new View(gl, _shaderService, scene, sceneCamera, viewport, cmf, autoExposure);
        _renderHost.Pipeline.AddPass(view);
        _input = new XInput2InputContext(_renderHost!.Window);

        _renderHost.Window.Update += (double deltaTimeSeconds) =>
        {
            _assets.ProcessPendingReloads();
            _input.PollEvents();

            var azimuthDelta = 0.0;
            if (_keysDown.Contains(ArrowLeftKeycode))
                azimuthDelta -= SunAzimuthRadiansPerSecond * deltaTimeSeconds;
            if (_keysDown.Contains(ArrowRightKeycode))
                azimuthDelta += SunAzimuthRadiansPerSecond * deltaTimeSeconds;

            var elevationDelta = 0.0;
            if (_keysDown.Contains(ArrowUpKeycode))
                elevationDelta += SunElevationRadiansPerSecond * deltaTimeSeconds;
            if (_keysDown.Contains(ArrowDownKeycode))
                elevationDelta -= SunElevationRadiansPerSecond * deltaTimeSeconds;

            if (azimuthDelta != 0.0 || elevationDelta != 0.0)
            {
                _sunAzimuthRadians += azimuthDelta;
                _sunElevationRadians = Math.Clamp(
                    _sunElevationRadians + elevationDelta,
                    MinSunElevationRadians,
                    MaxSunElevationRadians
                );
                _sunController!.SetSunDirection(
                    AtmosphereSunController.DirectionFromElevationAzimuth(
                        _sunElevationRadians,
                        _sunAzimuthRadians
                    )
                );
            }

            _sunController!.Update(deltaTimeSeconds);
        };

        foreach (var dev in _input.Mice)
        {
            dev.Scroll += _cameraController!.OnScroll;
            dev.MouseDown += _cameraController.OnMouseDown;
            dev.MouseUp += _cameraController.OnMouseUp;
            dev.MouseMove += _cameraController.OnMouseMove;
        }

        foreach (var dev in _input.Keyboards)
        {
            dev.KeyDown += OnKeyDown;
            dev.KeyUp += OnKeyUp;
            //Console.WriteLine(dev.Name);
        }
    }

    /// <summary>Walks up from the running assembly's directory to find the repo root
    /// (identified by <c>Chromancer.slnx</c>), so asset paths resolve the same whether the app
    /// is launched via <c>dotnet run</c> or the built executable directly.</summary>
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Chromancer.slnx")))
            dir = dir.Parent;

        return dir?.FullName
            ?? throw new InvalidOperationException(
                "Could not locate repo root (Chromancer.slnx not found in any parent directory)."
            );
    }

    private static void OnKeyDown(IKeyboard keyboard, Key key, int scancode)
    {
        // See _keysDown's doc comment: keyed by raw X11 keycode (scancode), not the
        // unreliable Key enum.
        _keysDown.Add(scancode);
    }

    private static void OnKeyUp(IKeyboard keyboard, Key key, int scancode)
    {
        _keysDown.Remove(scancode);
    }
}
