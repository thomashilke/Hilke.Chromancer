using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.XInput2Input;
using ImGuiNET;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL.Extensions.ImGui;
using Silk.NET.Windowing;

namespace Hilke.Chromancer.App;

public class Program
{
    private static Renderer? _renderer;
    private static View? _view;
    private static Scene? _scene;
    private static ClearSkyEnvironment? _environment;
    private static ImGuiController? _imGuiController;
    private static XInput2InputContext? _input;
    private static TurntableCameraController? _cameraController;
    private static readonly HashSet<int> _keysDown = new();
    private static double _latitudeDegrees = InitialLatitudeDegrees;
    private static double _timeOfDayHours = InitialTimeOfDayHours;

    // Arrow-key sun control: Left/Right hold to sweep latitude continuously; Up/Down each
    // press steps time-of-day by half an hour. Both funnel through the exact same
    // ClearSkyEnvironment.SetSunPosition(latitude, timeOfDay) call the initial OnLoad setup
    // uses -- this app never computes a sun elevation/azimuth or direction vector itself;
    // see ClearSkyEnvironment's own doc comment for why that math stays entirely inside the
    // renderer (SolarPosition, the type that actually does it, isn't even visible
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

        // The one thing this app instantiates to get a window, a GL context, and resource
        // loading -- see Renderer's doc comment. The Scene/Camera/View it renders, and the
        // IEnvironment that lights that scene (owned by the scene itself, see
        // Scene.Environment), are this app's own responsibility, built from OnLoad below.
        var renderer = new Renderer(options, shadersDir);
        _renderer = renderer;
        renderer.Loaded += OnLoad;
        renderer.Closing += OnClosing;

        renderer.Run();

        renderer.Dispose();
    }

    /// <summary>Fires while the window is about to close but the GL context is still
    /// alive -- releases every GL-owned resource this app built itself outside
    /// <see cref="Renderer"/>'s own facade methods (<see cref="View"/>, the scene's own
    /// <see cref="IEnvironment"/> (<see cref="Scene.Environment"/>), the ImGui overlay
    /// controller). <see cref="Renderer"/> already disposes its own resources (shader
    /// service, shared sphere mesh, ...) at this same point.</summary>
    private static void OnClosing()
    {
        _imGuiController?.Dispose();
        _view?.Dispose();
        _scene?.Environment?.Dispose();
    }

    private static void OnLoad()
    {
        var renderer = _renderer!;
        var meshesDir = Path.Combine(FindRepoRoot(), "assets", "meshes");

        var scene = renderer.CreateScene();
        _scene = scene;
        var camera = Camera.CreateDefault();

        // Physically-based clear-sky (S. Hillaire, EGSR 2020), sun placed from latitude +
        // time of day alone -- see ClearSkyEnvironment's own doc comment.
        // _latitudeDegrees/_timeOfDayHours are already seeded to their Initial* constants
        // via field initializers, so this matches the arrow-key state below exactly.
        var environment = renderer.CreateClearSkyEnvironment(_latitudeDegrees, _timeOfDayHours);
        _environment = environment;

        // IEnvironment never touches a Scene itself (see its own doc comment) -- attaching
        // it here is all this app does. Scene.Environment's setter pulls SkyEntity into
        // Entities transparently (see Scene's own doc comment); AmbientLight/Sun need no
        // copying at all -- consumers read them straight off scene.Environment. Moving the
        // sun (StepTimeOfDay/the latitude drag below, via SetSunPosition) mutates them in
        // place, so there is nothing here that can ever go stale.
        scene.Environment = environment;

        var reflectance = renderer.ConstantReflectance(0.6);
        var lambertian = renderer.CreateLambertianMaterial(reflectance);
        scene.Entities.Add(new SceneGeometry(renderer.CreateSphereMesh(), lambertian));

        // Gold's measured normal-incidence reflectance (F0), linear light -- the widely
        // cited RGB approximation from Real-Time Rendering 4th ed.'s metal F0 table.
        var goldReflectance = renderer.ReflectanceFromRgb(1.000, 0.766, 0.336);
        var gold = renderer.CreateMetallicRoughnessMaterial(
            goldReflectance,
            metallic: 1.0,
            roughness: 0.2
        );

        /*scene.Entities.Add(
            new SceneEntity(renderer.CreateMeshFromFile(Path.Combine(meshesDir, "tool.stl")), gold)
            {
                Transform = new Transform { Scale = new Vector3(0.05f, 0.05f, 0.05f) },
            }
        );*/

        scene.Entities.Add(
            new SceneGeometry(renderer.CreateSphereMesh(), gold)
            {
                Transform = new Transform
                {
                    Position = new Vector3(1.2f, 0f, 0f),
                    Scale = new Vector3(0.4f),
                },
            }
        );

        var orenNayar = renderer.CreateMetallicRoughnessMaterial(
            reflectance,
            metallic: 0.0,
            roughness: 0.9,
            facets: MicrofacetReflectanceType.Lambertian
        );
        scene.Entities.Add(
            new SceneGeometry(renderer.CreateSphereMesh(), orenNayar)
            {
                Transform = new Transform
                {
                    Position = new Vector3(-1.2f, 0f, 0f),
                    Scale = new Vector3(0.4f),
                },
            }
        );

        // Camera navigation stays this app's own responsibility -- see Renderer's doc
        // comment. The camera used to sit at a fixed distance under an arbitrary fixed 45°
        // FOV (pre camera-lens-FOV refactor); FieldOfViewYRadians is now derived from
        // Camera.CreateDefault's lens (a 50mm lens on a 24mm sensor gives ~27°, narrower
        // than that old default), so keep the sphere at roughly its previous on-screen size
        // by scaling distance by the same tan(halfFov) ratio the GL perspective projection
        // itself uses to map object size to NDC.
        const float previousFieldOfViewYRadians = MathF.PI / 4f;
        const float previousCameraDistance = 3f;
        var cameraDistance =
            previousCameraDistance
            * MathF.Tan(previousFieldOfViewYRadians * 0.5f)
            / MathF.Tan(camera.FieldOfViewYRadians * 0.5f);

        // Focus the lens on the main sphere's center -- the same distanceWorld the
        // turntable controller below places the camera at.
        camera.Lens = camera.Lens.WithDepthOfField(
            new DepthOfField(focusDistanceMm: camera.WorldUnitsToMillimeters(cameraDistance))
        );
        _cameraController = new TurntableCameraController(
            camera,
            target: Vector3.Zero,
            distanceWorld: cameraDistance
        );

        var view = new View(renderer);
        _view = view;

        _input = new XInput2InputContext(renderer.Window);

        // ImGui gets a standard Silk.NET SDL input context of its own, not the app's
        // XInput2InputContext used for camera/sun navigation below: Silk.NET's
        // ImGuiController calls IMouse.CaptureState(), which needs a working IMouse.Index --
        // XInput2Mouse (a from-scratch XInput2 backend, out of scope here) doesn't implement
        // it. The two input contexts coexist fine; each only drives what it was built for.
        var imGuiController = new ImGuiController(
            renderer.Gl!,
            renderer.Window,
            renderer.Window.CreateInput()
        );
        _imGuiController = imGuiController;

        // The view rendering the scene, and a tiny ImGui overlay drawn on top of it before
        // Silk.NET presents the frame -- two independent Renderer.Frame/Overlay handlers,
        // proving the two hooks are genuinely separate extension points (see Renderer's own
        // doc comment) even though this app only needs one of each. Renderer.Frame/Overlay
        // hand back only deltaTimeSeconds -- View owns and hides its own RenderPassContext.
        renderer.Frame += deltaTimeSeconds => view.Render(scene, camera, deltaTimeSeconds);
        renderer.Overlay += deltaTimeSeconds =>
        {
            imGuiController.Update((float)deltaTimeSeconds);

            ImGui.Begin("Chromancer");
            ImGui.Text($"Latitude: {_latitudeDegrees:F1} deg");
            ImGui.Text($"Time of day: {_timeOfDayHours:F2} h");
            ImGui.Text($"Frame time: {deltaTimeSeconds * 1000.0:F2} ms");
            ImGui.Text($"Exposure: {camera.Lens.Exposure}");
            ImGui.End();

            imGuiController.Render();
        };

        // Auto-exposure is a controller, not something View owns -- same "caller drives it
        // each frame" shape as _cameraController above, just fed by View.MeasuredSceneLuminance
        // (the raw metered signal View exposes) instead of mouse events. See AutoExposure's
        // own doc comment.
        var autoExposure = AutoExposure.CreateDefault();

        renderer.Window.Update += (double deltaTimeSeconds) =>
        {
            environment.Update(deltaTimeSeconds);
            autoExposure.Update(
                camera.Lens.Exposure,
                camera.Lens.SensorExposureGain(),
                view.MeasuredSceneLuminance,
                deltaTimeSeconds
            );

            camera.Lens = camera.Lens.WithExposure(autoExposure.Exposure);

            _input.PollEvents();

            var latitudeDelta = 0.0;
            if (_keysDown.Contains(ArrowLeftKeycode))
                latitudeDelta -= LatitudeDegreesPerSecond * deltaTimeSeconds;
            if (_keysDown.Contains(ArrowRightKeycode))
                latitudeDelta += LatitudeDegreesPerSecond * deltaTimeSeconds;

            if (latitudeDelta != 0.0)
            {
                _latitudeDegrees = Math.Clamp(_latitudeDegrees + latitudeDelta, -90.0, 90.0);
                environment.SetSunPosition(_latitudeDegrees, _timeOfDayHours);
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
    /// into [0, 24)) and re-applies it through <see cref="ClearSkyEnvironment.SetSunPosition"/>
    /// alongside the current Left/Right-controlled latitude -- see the field/const block
    /// above for the two controls' split. Fires once per physical Up/Down keydown
    /// (including OS auto-repeat while held, giving a "hold to fast-forward through the
    /// day" feel).</summary>
    private static void StepTimeOfDay(double deltaHours)
    {
        if (_environment is not { } environment)
            return;

        _timeOfDayHours = ((_timeOfDayHours + deltaHours) % 24.0 + 24.0) % 24.0;
        environment.SetSunPosition(_latitudeDegrees, _timeOfDayHours);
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
