using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Hilke.Chromancer.XInput2Input;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;

namespace Hilke.Chromancer.FurnaceTest;

/// <summary>
/// BRDF "furnace test" app: a 10x11 grid of spheres sweeping material (row) x roughness
/// (column) parameters -- mirroring Filament's material_parameters.png reference chart --
/// lit purely by image-based lighting, no direct/punctual light, so any per-column
/// brightness drift is attributable only to the BRDF's own energy (non-)conservation.
/// Toggle 'E' between a uniform white furnace environment and the real
/// <c>assets/environment/pretoria_gardens_4k.exr</c> HDRI; toggle 'M' to enable/disable the
/// GGX multi-scatter energy-compensation lobe (<see cref="MetallicRoughnessMaterial.Parameters.MultiScatterCompensation"/>)
/// and watch the furnace-test flatness appear/disappear at high roughness.
/// </summary>
public class Program
{
    private static Renderer? _renderer;
    private static View? _view;
    private static Scene? _scene;
    private static TurntableCameraController? _cameraController;
    private static XInput2InputContext? _input;
    private static EnvironmentLight? _environmentLight;
    private static EnvironmentMapAssetImporter? _environmentMapImporter;
    private static LdrImage? _whiteImage;
    private static LdrImage? _exrImage;
    private static bool _usingEnvironmentMap;
    private static List<
        MaterialInstance<MetallicRoughnessMaterial.Parameters>
    >? _metallicRoughnessInstances;
    private static bool _multiScatterCompensationEnabled;

    // Edge-triggered toggle keys, tracked by raw X11 hardware keycode -- see
    // XInput2InputContext.HandleKeyboardEvent's doc comment (a bare cast of the X11
    // keycode, not a keysym-mapped Silk.NET Key). Standard XKB "us" keycode set: X11
    // keycode = Linux evdev keycode + 8. Distinct from a level-triggered "held" set
    // (App/Program.cs's arrow-key sun control) since these are momentary press-to-toggle
    // actions that must fire exactly once per physical press despite X11 key auto-repeat.
    // NOTE: 26 is the standard US-QWERTY X11 keycode for 'E' (evdev KEY_E=18, +8). This
    // dev environment's active XKB layout is actually Dvorak-alt-intl (confirmed via
    // `setxkbmap -query`/`xmodmap -pke`), where physical keycode 26 produces
    // period/greater instead and 'e' is produced by keycode 40 -- a pre-existing
    // XInput2InputContext limitation (bare hardware-keycode cast, no keysym/layout
    // resolution -- see App/Program.cs's matching comment on its own arrow-key handling)
    // this app inherits, not something fixed here. Set to whatever this build/manual test
    // confirms actually fires 'E' on the machine running it.
    private const int EnvironmentToggleKeycode = 40; // 'E' (this system's active layout)
    private const int MultiScatterToggleKeycode = 58; // 'M'
    private static bool _environmentKeyHeld;
    private static bool _multiScatterKeyHeld;
    private static bool _environmentTogglePending;
    private static bool _multiScatterTogglePending;
    private const double ToggleCooldownSeconds = 1.0;
    private static double _environmentToggleCooldownRemaining;
    private static double _multiScatterToggleCooldownRemaining;

    private const int ColumnCount = 11; // roughness 0.0..1.0, step 0.1
    private const int RowCount = 10;
    private const float Spacing = 1.0f;
    private const float SphereScale = 0.4f;

    public static void Main(string[] args)
    {
        Silk.NET.Input.Sdl.SdlInput.RegisterPlatform();
        Silk.NET.Input.Sdl.SdlInput.Use();

        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(1600, 900),
            Title = "Chromancer Furnace Test",
        };

        var shadersDir = Path.Combine(FindRepoRoot(), "assets", "shaders");

        // Fixed exposure (see the camera construction in OnLoad) -- opt out of the
        // reasonable-default auto-exposure metering, which would otherwise fight this
        // diagnostic tool's deliberately controlled brightness comparison (see OnLoad's own
        // remarks on why a log-averaged metered exposure doesn't work for this scene).
        _renderer = new Renderer(options, shadersDir);
        _renderer.Loaded += OnLoad;
        _renderer.Closing += OnClosing;

        _renderer.Run();

        _renderer.Dispose();
    }

    /// <summary>Fires while the window is about to close but the GL context is still
    /// alive -- releases every GL-owned resource this app built itself outside
    /// <see cref="Renderer"/>'s own facade methods (<see cref="View"/>, the scene's own
    /// <see cref="IEnvironment"/> (<see cref="Scene.Environment"/>) -- this app's own
    /// trivial <see cref="AmbientOnlyEnvironment"/> adapter wrapping its hand-built
    /// <see cref="EnvironmentLight"/>, since this app's environment-toggle behavior has no
    /// equivalent in <see cref="ClearSkyEnvironment"/>/<see cref="ImageBasedEnvironment"/>'s
    /// declarative surface). <see cref="Renderer"/> already disposes its own resources
    /// (shader service, shared sphere mesh, ...) at this same point.</summary>
    private static void OnClosing()
    {
        _view?.Dispose();
        _scene?.Environment?.Dispose();
    }

    private static void OnLoad()
    {
        var renderer = _renderer!;
        var gl = renderer.Gl!;
        var shaders = renderer.ShaderService!;
        var range = renderer.Range;
        var cmf = renderer.ColorMatchingFunctions;
        var illuminant = StandardIlluminants.D65(range);

        var scene = renderer.CreateScene();
        _scene = scene;
        var camera = Camera.CreateDefault();

        // --- Material grid: 10 rows (materials) x 11 columns (roughness 0.0..1.0) ---
        var metallicRoughnessFamily = new MetallicRoughnessMaterial(shaders);

        var rows = new (string Name, SpectralDistribution BaseColor, double Metallic)[]
        {
            // Dielectrics: reference base colors, no measured IOR needed -- Metallic=0
            // uses BaseColor directly as diffuse albedo.
            ("White", SpectralDistribution.Constant(range, 0.9), 0.0),
            ("Green", SpectralDistribution.FromRgb(range, cmf, illuminant, 0.05, 0.45, 0.10), 0.0),
            ("Red", SpectralDistribution.FromRgb(range, cmf, illuminant, 0.55, 0.04, 0.04), 0.0),
            // Conductors: MeasuredIorPresets gives tabulated complex IOR
            // n(lambda) + i k(lambda); Metallic=1 uses BaseColor as specular F0, so each
            // row's color is the *actual* normal-incidence Fresnel reflectance derived
            // from that measured IOR (Fresnel.Spectral(airIor=1, ior, cosThetaI=1)), not
            // a hand-picked/approximated RGB triplet like the dielectric rows above.
            ("Gold", Fresnel.Spectral(1.0, MeasuredIorPresets.Gold(range), 1.0), 1.0),
            ("Copper", Fresnel.Spectral(1.0, MeasuredIorPresets.Copper(range), 1.0), 1.0),
            ("Chromium", Fresnel.Spectral(1.0, MeasuredIorPresets.Chromium(range), 1.0), 1.0),
            ("Nickel", Fresnel.Spectral(1.0, MeasuredIorPresets.Nickel(range), 1.0), 1.0),
            ("Aluminium", Fresnel.Spectral(1.0, MeasuredIorPresets.Aluminium(range), 1.0), 1.0),
            (
                "TungstenCarbide",
                Fresnel.Spectral(1.0, MeasuredIorPresets.TungstenCarbide(range), 1.0),
                1.0
            ),
            (
                "HighSpeedSteel",
                Fresnel.Spectral(1.0, MeasuredIorPresets.HighSpeedSteel(range), 1.0),
                1.0
            ),
        };

        _metallicRoughnessInstances =
            new List<MaterialInstance<MetallicRoughnessMaterial.Parameters>>();
        for (var r = 0; r < RowCount; r++)
        {
            for (var c = 0; c < ColumnCount; c++)
            {
                var roughness = c / (double)(ColumnCount - 1);
                var instance = new MaterialInstance<MetallicRoughnessMaterial.Parameters>(
                    metallicRoughnessFamily,
                    new MetallicRoughnessMaterial.Parameters(
                        rows[r].BaseColor,
                        rows[r].Metallic,
                        roughness,
                        MultiScatterCompensation: false
                    )
                );
                _metallicRoughnessInstances.Add(instance);

                var x = (c - (ColumnCount - 1) / 2f) * Spacing;
                var y = ((RowCount - 1) / 2f - r) * Spacing; // row 0 (White) on top
                scene.Entities.Add(
                    new SceneGeometry(renderer.CreateSphereMesh(), instance)
                    {
                        Transform = new Transform
                        {
                            Position = new Vector3(x, y, 0f),
                            Scale = new Vector3(SphereScale),
                        },
                    }
                );
            }
        }
        // Punctual "furnace" light: MetallicRoughnessMaterial.Parameters.MultiScatterCompensation
        // only affects metallic_roughness.glsl's per-light specular term -- see that
        // shader's uMultiScatterCompensation comment: deliberately NOT applied to the
        // image-based-lighting branch, which uses a different prefiltered-environment
        // approximation the punctual Ess/Eavg tables weren't derived for. A pure-IBL scene
        // (scene.Lights empty) can therefore never make the 'M' toggle visible -- confirmed
        // by reading the shader and by an identical-pixel screenshot diff before this light
        // was added. This single, spectrally flat ("furnace") directional light -- same
        // flat-illuminant convention BrdfBench's own furnace-test harness uses (see
        // BrdfBench/Program.cs's flatIlluminant) -- drives the actual multi-scatter
        // energy-compensation demonstration; the white/EXR environment toggle remains the
        // ambient backdrop/reflection term layered on top of it. Always on, independent of
        // the 'E' toggle. Direction matches App/Program.cs's sun angle (known to read well
        // against this camera's default framing).
        var furnaceIlluminant = SpectralDistribution.Constant(range, 1.0);
        scene.Lights.Add(
            new DirectionalLight
            {
                DirectionWorld = Vector3.Normalize(new Vector3(0.4f, 0.6f, 1f)),
                Illuminant = furnaceIlluminant,
            }
        );

        // --- Camera, framed to the grid's fixed world-space extents ---
        // Fixed exposure, deliberately NOT auto-exposure (see Renderer's autoExposureEnabled:
        // false above): that metering log-averages luminance over the WHOLE rendered frame,
        // but this scene's background (the off-screen RenderTarget's own hardcoded clear
        // color, see SpectralShadingPass.Execute) is always exactly zero radiance and covers
        // most of the frame area around the small sphere grid -- unlike App/Program.cs's
        // scene, where a full-viewport atmosphere sky-dome means every pixel has nonzero
        // luminance. Zero-radiance pixels stay zero at any exposure (0 * anything = 0), so
        // the frame average can never reach auto-exposure's target luminance; the PID keeps
        // integrating error and driving exposure toward its upper bound, blowing every
        // sphere out to white a few frames after launch (confirmed: the grid looked
        // correctly exposed only in the first couple of frames, before auto-exposure's
        // setpoint search overshot). A single exposure, analytically seeded from the
        // punctual furnace light's own Lambertian response (same technique
        // App/Program.cs uses for its sun), sidesteps the metering bias entirely --
        // appropriate for a diagnostic/comparison tool anyway (deterministic, reproducible
        // brightness with no convergence lag when toggling 'E'/'M').
        var whiteReflectanceSeed = SpectralDistribution.Constant(range, 0.9);
        var apertureIrradianceFactorSeed = ThinLensCamera.ApertureIrradianceFactorForFNumber(4.0);
        var maxRadianceXyzSeed = SpectralLambertianShading.Shade(
            furnaceIlluminant,
            whiteReflectanceSeed,
            1.0,
            cmf
        );
        var fixedExposure =
            maxRadianceXyzSeed.Y > 0.0
                ? 1.0 / (maxRadianceXyzSeed.Y * apertureIrradianceFactorSeed)
                : 1.0;

        camera.Lens = new ThinLensCamera(
            focalLengthMm: 24.0,
            fNumber: 1.4,
            // No dispersion: this is a materials-comparison diagnostic tool, not a
            // photographic demo -- camera-lens chromatic fringing is an irrelevant
            // confound here, and at this grid's wide field of view it visibly bleeds
            // adjacent edge spheres' silhouettes into each other (confirmed while
            // debugging: with SellmeierGlass.NBk7, per-channel radial magnification
            // differences merged neighboring edge-column spheres into one blob under
            // pixel-level brightness analysis).
            dispersion: SellmeierGlass.NBk7, //new NoDispersionGlass(),
            sensorSensitivity: 1.0,
            // No grain: this is a diagnostic tool, noise would mask energy-conservation
            // differences between spheres.
            sensorNoiseAmount: 0.0,
            exposure: fixedExposure / Math.Pow(4 - 1.4, 2),
            toneMapper: ToneMapOperator.Aces
        ).WithDepthOfField(new DepthOfField(focusDistanceMm: camera.WorldUnitsToMillimeters(1.0f)));

        var halfWidth = (ColumnCount - 1) / 2f * Spacing + SphereScale;
        var halfHeight = (RowCount - 1) / 2f * Spacing + SphereScale;
        var tanHalfFovY = MathF.Tan(camera.FieldOfViewYRadians / 2f);
        var aspect = (float)renderer.Window.FramebufferSize.X / renderer.Window.FramebufferSize.Y;
        var distanceForHeight = halfHeight / tanHalfFovY;
        var distanceForWidth = halfWidth / (tanHalfFovY * aspect);
        var cameraDistance = MathF.Max(distanceForHeight, distanceForWidth) * 1.15f;

        _cameraController = new TurntableCameraController(
            camera,
            target: Vector3.Zero,
            distanceWorld: cameraDistance
        );

        var view = new View(renderer);
        _view = view;
        renderer.Frame += deltaTimeSeconds => view.Render(scene, camera, deltaTimeSeconds);

        // --- Environment: white furnace by default, EXR HDRI lazily on first 'E' toggle ---
        var whiteRgba = new byte[16 * 8 * 4];
        Array.Fill(whiteRgba, (byte)255);
        _whiteImage = new LdrImage(16, 8, whiteRgba);

        _environmentMapImporter = new EnvironmentMapAssetImporter(gl, range);
        _environmentLight = new EnvironmentLight(
            _environmentMapImporter.BuildFromImage(_whiteImage),
            // Kept at a moderate scale (same reasoning as App/Program.cs's atmosphere
            // ambient): at higher scales the flat-white ambient IBL alone pushes every
            // sphere pixel deep into ACES's highlight rolloff, crushing the punctual
            // furnace light's roughness/multi-scatter-compensation-driven brightness
            // differences to invisible (confirmed by an identical-pixel screenshot diff at
            // intensity 1.0 pre-illuminant-weighting -- see RgbSpectralUpsampling
            // .ReferenceIlluminantPerBand's doc comment: reconstructing an environment
            // texel now divides by ~105x more than the old unweighted reconstruction did,
            // so this constant is rescaled by that same factor from its old 0.1).
            intensity: 10.5
        );
        scene.Environment = new AmbientOnlyEnvironment(_environmentLight);

        _input = new XInput2InputContext(renderer.Window);

        renderer.Window.Update += (double deltaTimeSeconds) =>
        {
            _input.PollEvents();

            // Deferred to here (not run inline inside OnKeyDown), AND debounced by a
            // cooldown, for the same underlying reason: a single physical keypress can be
            // reported more than once -- e.g. through more than one
            // XInput2InputContext.Keyboards device, as X11/XTest key injection can produce
            // -- and the echo's latency isn't bounded by one frame when the triggered work
            // itself blocks for seconds (ToggleEnvironment's EXR decode): draining the
            // queue before dispatching (see PollEvents above) only coalesces echoes that
            // arrive *before* the block starts, not ones the X server queues *during* it,
            // which then fire on a later Update tick right after the block finally
            // returns. Reproduced without the cooldown: one physical 'E' press logged
            // "Pretoria Gardens (EXR)" immediately followed by "White furnace". The
            // cooldown drops any repeat request for the same toggle within
            // ToggleCooldownSeconds of the last one actually applied -- well past any
            // duplicate-device echo latency observed, short enough no legitimate
            // deliberate re-press feels unresponsive.
            _environmentToggleCooldownRemaining = Math.Max(
                0.0,
                _environmentToggleCooldownRemaining - deltaTimeSeconds
            );
            _multiScatterToggleCooldownRemaining = Math.Max(
                0.0,
                _multiScatterToggleCooldownRemaining - deltaTimeSeconds
            );

            if (_environmentTogglePending)
            {
                _environmentTogglePending = false;
                if (_environmentToggleCooldownRemaining <= 0.0)
                {
                    _environmentToggleCooldownRemaining = ToggleCooldownSeconds;
                    ToggleEnvironment();
                }
            }
            if (_multiScatterTogglePending)
            {
                _multiScatterTogglePending = false;
                if (_multiScatterToggleCooldownRemaining <= 0.0)
                {
                    _multiScatterToggleCooldownRemaining = ToggleCooldownSeconds;
                    ToggleMultiScatterCompensation();
                }
            }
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
        }

        Console.WriteLine(
            "Furnace test: rows (top to bottom) = White/Green/Red/Gold/Copper/Chromium/Nickel/Aluminium/TungstenCarbide/HighSpeedSteel, columns (left to right) = roughness 0.0..1.0."
        );
        Console.WriteLine(
            "Controls: left-drag orbit, middle-drag pan, scroll zoom | E = toggle white furnace / Pretoria Gardens environment | M = toggle multi-scatter energy compensation"
        );
    }

    private static void ToggleEnvironment()
    {
        _usingEnvironmentMap = !_usingEnvironmentMap;
        if (_usingEnvironmentMap && _exrImage is null)
        {
            Console.WriteLine(
                "[furnace] decoding pretoria_gardens_4k.exr (may take a few seconds)..."
            );
            var exrPath = Path.Combine(
                FindRepoRoot(),
                "assets",
                "environment",
                "pretoria_gardens_4k.exr"
            );
            _exrImage = HdrEnvironmentImage.LoadAndToneMap(
                exrPath,
                128,
                64,
                exposure: 1.0,
                ToneMapOperator.Aces
            );
            Console.WriteLine("[furnace] decode complete.");
        }

        var source = _usingEnvironmentMap ? _exrImage! : _whiteImage!;
        _environmentLight!.ReplaceTextures(_environmentMapImporter!.BuildFromImage(source));
        Console.WriteLine(
            $"[furnace] environment: {(_usingEnvironmentMap ? "Pretoria Gardens (EXR)" : "White furnace")}"
        );
    }

    private static void ToggleMultiScatterCompensation()
    {
        _multiScatterCompensationEnabled = !_multiScatterCompensationEnabled;
        for (var i = 0; i < _metallicRoughnessInstances!.Count; i++)
        {
            var instance = _metallicRoughnessInstances[i];
            instance.Parameters = instance.Parameters with
            {
                MultiScatterCompensation = _multiScatterCompensationEnabled,
            };
        }

        Console.WriteLine(
            $"[furnace] multi-scatter compensation: {(_multiScatterCompensationEnabled ? "ON" : "OFF")}"
        );
    }

    /// <summary>Walks up from the running assembly's directory to find the repo root
    /// (identified by <c>Chromancer.slnx</c>), so asset paths resolve the same whether the
    /// app is launched via <c>dotnet run</c> or the built executable directly.</summary>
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
        if (scancode == EnvironmentToggleKeycode && !_environmentKeyHeld)
        {
            _environmentKeyHeld = true;
            _environmentTogglePending = true;
        }
        else if (scancode == MultiScatterToggleKeycode && !_multiScatterKeyHeld)
        {
            _multiScatterKeyHeld = true;
            _multiScatterTogglePending = true;
        }
    }

    private static void OnKeyUp(IKeyboard keyboard, Key key, int scancode)
    {
        if (scancode == EnvironmentToggleKeycode)
            _environmentKeyHeld = false;
        else if (scancode == MultiScatterToggleKeycode)
            _multiScatterKeyHeld = false;
    }

    /// <summary>
    /// Minimal <see cref="IEnvironment"/> wrapping this app's own hand-built
    /// <see cref="EnvironmentLight"/> -- the white-furnace/EXR toggle
    /// (<see cref="ToggleEnvironment"/>) swaps textures on that same instance via
    /// <see cref="EnvironmentLight.ReplaceTextures"/>, which has no equivalent in
    /// <see cref="ClearSkyEnvironment"/>/<see cref="ImageBasedEnvironment"/>'s declarative
    /// surface, so this app implements its own trivial adapter instead: no sun, no
    /// background sky-dome, and disposing it just disposes the wrapped
    /// <see cref="EnvironmentLight"/>.
    /// </summary>
    private sealed class AmbientOnlyEnvironment : IEnvironment
    {
        public EnvironmentLight AmbientLight { get; }

        public SunLight? Sun => null;

        public SceneGeometry? SkyEntity => null;

        public AmbientOnlyEnvironment(EnvironmentLight ambientLight) => AmbientLight = ambientLight;

        public void Update(double deltaTimeSeconds) { }

        public void Dispose() => AmbientLight.Dispose();
    }

    /// <summary>Zero-dispersion "glass" -- returns the same refractive index at every
    /// wavelength, so <see cref="ThinLensCamera.RadialMagnification"/> is exactly 1 for
    /// every band and <see cref="CameraOpticsPass"/>'s 3-tap chromatic-aberration
    /// approximation becomes a no-op. See the <see cref="ThinLensCamera"/> constructor
    /// call's comment above for why this diagnostic app deliberately opts out of lens
    /// chromatic fringing.</summary>
    private readonly struct NoDispersionGlass : IGlassDispersion
    {
        public double IndexAt(double wavelengthNm) => 1.5;
    }
}
