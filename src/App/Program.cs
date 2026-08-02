using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.XInput2Input;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;

namespace Hilke.Chromancer.App;

public class Program
{
    private static Renderer? _renderer;
    private static XInput2InputContext? _input;
    private static TurntableCameraController? _cameraController;
    private static readonly HashSet<int> _keysDown = new();
    private static double _latitudeDegrees = InitialLatitudeDegrees;
    private static double _timeOfDayHours = InitialTimeOfDayHours;

    // Arrow-key sun control: Left/Right hold to sweep latitude continuously; Up/Down each
    // press steps time-of-day by half an hour. Both funnel through the exact same
    // RendererEnvironment.SetClearSky(latitude, timeOfDay) call the initial OnLoad setup
    // uses -- this app never computes a sun elevation/azimuth or direction vector itself;
    // see RendererEnvironment's own doc comment for why that math stays entirely inside
    // the renderer (SolarPosition, the type that actually does it, isn't even visible
    // outside the Rendering assembly). Keyed by raw X11 keycode (the KeyDown/KeyUp event's
    // int scancode argument), not Silk.NET's Key enum: XInput2InputContext.HandleKeyboardEvent
    // does `(Key)devEvent->detail` -- a bare cast of the X11 hardware keycode, not a
    // keysym-mapped value -- so e.g. the Down arrow (X11/evdev keycode 116) never actually
    // equals Key.Down (a different, GLFW-derived numeric value); relying on the Key enum
    // here would silently never fire. Fixing that mapping is a separate, pre-existing
    // XInput2Input concern (would need an XKeycodeToKeysym P/Invoke plus a full keysym
    // table) -- out of scope for sun control, which only needs these four keys. Values
    // below are the standard X11 "evdev" XKB keycode set (X11 keycode = Linux evdev
    // keycode + 8), confirmed against this app's own event log.
    private const int ArrowLeftKeycode = 113;
    private const int ArrowRightKeycode = 114;
    private const int ArrowUpKeycode = 111;
    private const int ArrowDownKeycode = 116;

    private const double LatitudeDegreesPerSecond = 15.0;
    private const double InitialLatitudeDegrees = 47.0;
    private const double InitialTimeOfDayHours = 9.5;
    private const double TimeOfDayStepHours = 0.5;

    public static void Main(string[] args)
    {
        Silk.NET.Input.Sdl.SdlInput.RegisterPlatform();
        Silk.NET.Input.Sdl.SdlInput.Use();

        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(800, 600),
            Title = "My first Silk.NET applicatione",
        };

        var shadersDir = Path.Combine(FindRepoRoot(), "assets", "shaders");

        // The one thing this app instantiates to get a window, a GL context, and a scene
        // it can describe by intent -- see Renderer's doc comment.
        var renderer = new Renderer(options, shadersDir);
        _renderer = renderer;
        renderer.Loaded += OnLoad;

        renderer.Run();

        renderer.Dispose();
    }

    private static void OnLoad()
    {
        var renderer = _renderer!;
        var environment = renderer.Environment!;
        var meshesDir = Path.Combine(FindRepoRoot(), "assets", "meshes");

        // Physically-based clear-sky (S. Hillaire, EGSR 2020), sun placed from latitude +
        // time of day alone -- see RendererEnvironment.SetClearSky's doc comment.
        // _latitudeDegrees/_timeOfDayHours are already seeded to their Initial* constants
        // via field initializers, so this matches the arrow-key state below exactly.
        environment.SetClearSky(latitudeDegrees: _latitudeDegrees, timeOfDayHours: _timeOfDayHours);

        var reflectance = renderer.ConstantReflectance(0.6);
        var lambertian = renderer.CreateLambertianMaterial(reflectance);
        renderer.AddSphere(lambertian);

        // Gold's measured normal-incidence reflectance (F0), linear light -- the widely
        // cited RGB approximation from Real-Time Rendering 4th ed.'s metal F0 table.
        var goldReflectance = renderer.ReflectanceFromRgb(1.000, 0.766, 0.336);
        var gold = renderer.CreateMetallicRoughnessMaterial(
            goldReflectance,
            metallic: 1.0,
            roughness: 0.2
        );

        renderer.AddMeshFromFile(
            Path.Combine(meshesDir, "tool.stl"),
            gold,
            new Transform { Scale = new Vector3(0.05f, 0.05f, 0.05f) }
        );

        renderer.AddSphere(
            gold,
            new Transform { Position = new Vector3(1.2f, 0f, 0f), Scale = new Vector3(0.4f) }
        );

        var orenNayar = renderer.CreateMetallicRoughnessMaterial(
            reflectance,
            metallic: 0.0,
            roughness: 0.9,
            facets: MicrofacetReflectanceType.Lambertian
        );
        renderer.AddSphere(
            orenNayar,
            new Transform { Position = new Vector3(-1.2f, 0f, 0f), Scale = new Vector3(0.4f) }
        );

        // Camera navigation stays this app's own responsibility -- see Renderer's doc
        // comment. The camera used to sit at a fixed distance under an arbitrary fixed 45°
        // FOV (pre camera-lens-FOV refactor); FieldOfViewYRadians is now derived from
        // Renderer's default lens (a 50mm lens on a 24mm sensor gives ~27°, narrower than
        // that old default), so keep the sphere at roughly its previous on-screen size by
        // scaling distance by the same tan(halfFov) ratio the GL perspective projection
        // itself uses to map object size to NDC.
        const float previousFieldOfViewYRadians = MathF.PI / 4f;
        const float previousCameraDistance = 3f;
        var cameraDistance =
            previousCameraDistance
            * MathF.Tan(previousFieldOfViewYRadians * 0.5f)
            / MathF.Tan(renderer.Camera.FieldOfViewYRadians * 0.5f);

        // Focus the lens on the main sphere's center -- the same distanceWorld the
        // turntable controller below places the camera at.
        renderer.Camera.Lens = renderer.Camera.Lens.WithDepthOfField(
            new DepthOfField(
                focusDistanceMm: renderer.Camera.WorldUnitsToMillimeters(cameraDistance)
            )
        );
        _cameraController = new TurntableCameraController(
            renderer.Camera,
            target: Vector3.Zero,
            distanceWorld: cameraDistance
        );

        _input = new XInput2InputContext(renderer.Window);

        renderer.Window.Update += (double deltaTimeSeconds) =>
        {
            renderer.Render(deltaTimeSeconds);
            _input.PollEvents();

            var latitudeDelta = 0.0;
            if (_keysDown.Contains(ArrowLeftKeycode))
                latitudeDelta -= LatitudeDegreesPerSecond * deltaTimeSeconds;
            if (_keysDown.Contains(ArrowRightKeycode))
                latitudeDelta += LatitudeDegreesPerSecond * deltaTimeSeconds;

            if (latitudeDelta != 0.0)
            {
                _latitudeDegrees = Math.Clamp(_latitudeDegrees + latitudeDelta, -90.0, 90.0);
                environment.SetClearSky(_latitudeDegrees, _timeOfDayHours);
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

    /// <summary>Steps the live time-of-day state by <paramref name="deltaHours"/> (wrapping
    /// into [0, 24)) and re-applies it through <see cref="RendererEnvironment.SetClearSky"/>
    /// alongside the current Left/Right-controlled latitude -- see the field/const block
    /// above for the two controls' split. Fires once per physical Up/Down keydown
    /// (including OS auto-repeat while held, giving a "hold to fast-forward through the
    /// day" feel).</summary>
    private static void StepTimeOfDay(double deltaHours)
    {
        if (_renderer?.Environment is not { } environment)
            return;

        _timeOfDayHours = ((_timeOfDayHours + deltaHours) % 24.0 + 24.0) % 24.0;
        environment.SetClearSky(_latitudeDegrees, _timeOfDayHours);
    }

    private static void OnKeyDown(IKeyboard keyboard, Key key, int scancode)
    {
        _keysDown.Add(scancode);

        if (scancode == ArrowUpKeycode)
            StepTimeOfDay(TimeOfDayStepHours);
        else if (scancode == ArrowDownKeycode)
            StepTimeOfDay(-TimeOfDayStepHours);
    }

    private static void OnKeyUp(IKeyboard keyboard, Key key, int scancode)
    {
        _keysDown.Remove(scancode);
    }
}
