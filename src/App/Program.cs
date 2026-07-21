using System;
using System.IO;
using System.Numerics;
using Assets;
using Rendering;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Spectral;
using XInput2Input;

public class Program
{
    private static RenderHost? _renderHost;
    private static XInput2InputContext? _input;
    private static AssetManager? _assets;
    private static DirectoryWatcher? _shaderWatcher;
    private static Handle<GLShaderProgram>? _spectralShadingHandle;
    private static Handle<GLShaderProgram>? _spectralResolveHandle;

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
    /// alive — releases every GL-owned resource <see cref="OnLoad"/> created outside the
    /// pipeline (the pipeline's own passes are disposed by <see cref="Rendering.RenderHost"/>
    /// itself at the same point). Disposing these after <see cref="RenderHost.Run"/>
    /// returns is too late: by then the native context is already torn down.</summary>
    private static void OnClosing()
    {
        _shaderWatcher?.Dispose();
        _spectralShadingHandle?.Value.Dispose();
        _spectralResolveHandle?.Value.Dispose();
    }

    private static void OnScroll(IMouse mouse, ScrollWheel scrollWheel)
    {
        //Console.WriteLine($"mouse {mouse.Index} scroll {scrollWheel.X}, {scrollWheel.Y}");
    }

    private static void OnLoad()
    {
        var gl = _renderHost!.Gl!;

        _assets = new AssetManager();
        _assets.AssetReloaded += path => Console.WriteLine($"[hot-reload] reloaded: {path}");
        _assets.AssetReloadFailed += (path, ex) =>
            Console.WriteLine($"[hot-reload] FAILED to reload {path}:\n{ex.Message}");

        var shadersDir = Path.Combine(FindRepoRoot(), "assets", "shaders");

        var range = SpectralRange.Default;
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var reflectance = SpectralDistribution.Constant(range, 0.6);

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
        var maxRadianceXyz = SpectralLambertianShading.Shade(illuminant, reflectance, 1.0, cmf);
        var exposure =
            maxRadianceXyz.Y > 0.0 ? 1.0 / (maxRadianceXyz.Y * apertureIrradianceFactor) : 1.0;

        var lens = new ThinLensCamera(
            focalLengthMm: 50.0,
            fNumber: fNumber,
            dispersion: SellmeierGlass.NBk7,
            sensorSensitivity: 1.0,
            exposure: exposure,
            toneMapper: ToneMapOperator.Aces
        );
        var sceneCamera = new Camera(lens);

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
        sceneCamera.Transform.Position = new Vector3(0f, 0f, cameraDistance);

        var (sphereVertices, sphereIndices) = SphereMeshGenerator.Create();
        var sphereMesh = new GLMesh(gl, sphereVertices, sphereIndices);
        var spectralTarget = new RenderTarget(
            gl,
            _renderHost.Window.FramebufferSize.X,
            _renderHost.Window.FramebufferSize.Y
        );

        var shadingShaderPath = Path.Combine(shadersDir, "spectral_shading.glsl");
        _spectralShadingHandle = _assets.Load(shadingShaderPath, new ShaderAssetImporter(gl));
        var previousShadingProgram = _spectralShadingHandle.Value;
        _spectralShadingHandle.Reloaded += program =>
        {
            previousShadingProgram.Dispose();
            previousShadingProgram = program;
        };

        var resolveShaderPath = Path.Combine(shadersDir, "spectral_resolve.glsl");
        _spectralResolveHandle = _assets.Load(resolveShaderPath, new ShaderAssetImporter(gl));
        var previousResolveProgram = _spectralResolveHandle.Value;
        _spectralResolveHandle.Reloaded += program =>
        {
            previousResolveProgram.Dispose();
            previousResolveProgram = program;
        };

        _shaderWatcher = new DirectoryWatcher(_assets, shadersDir);

        var scene = new Scene(range);
        scene.Entities.Add(new SceneEntity(sphereMesh, new LambertianMaterial(reflectance)));
        scene.Lights.Add(
            new DirectionalLight
            {
                DirectionWorld = new Vector3(0.4f, 0.6f, 1f),
                Illuminant = illuminant,
            }
        );

        _renderHost.Pipeline.AddPass(
            new SpectralShadingPass(
                gl,
                () => _spectralShadingHandle!.Value,
                spectralTarget,
                scene,
                sceneCamera,
                cmf
            )
        );
        var viewport = new Viewport(
            0,
            0,
            _renderHost.Window.FramebufferSize.X,
            _renderHost.Window.FramebufferSize.Y
        );
        _renderHost.Pipeline.AddPass(
            new SpectralResolvePass(gl, () => _spectralResolveHandle!.Value, sceneCamera, viewport)
        );
        _input = new XInput2InputContext(_renderHost!.Window);

        _renderHost.Window.Update += (double _) =>
        {
            _assets.ProcessPendingReloads();
            _input.PollEvents();
        };

        foreach (var dev in _input.Mice)
        {
            dev.Scroll += OnScroll;
            dev.MouseDown += OnMouseDown;
            dev.MouseMove += OnMouseMove;

            //Console.WriteLine(dev.Name);
        }

        foreach (var dev in _input.Keyboards)
        {
            dev.KeyDown += OnKeyDown;
            //Console.WriteLine(dev.Name);
        }
    }

    /// <summary>Walks up from the running assembly's directory to find the repo root
    /// (identified by <c>TestSDL.slnx</c>), so asset paths resolve the same whether the app
    /// is launched via <c>dotnet run</c> or the built executable directly.</summary>
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TestSDL.slnx")))
            dir = dir.Parent;

        return dir?.FullName
            ?? throw new InvalidOperationException(
                "Could not locate repo root (TestSDL.slnx not found in any parent directory)."
            );
    }

    private static void OnMouseMove(IMouse mouse, Vector2 vector)
    {
        //Console.WriteLine($"Mouse {mouse.Name} moved to {mouse.Position.X}, {mouse.Position.Y}");
    }

    private static void OnMouseDown(IMouse mouse, MouseButton button)
    {
        //Console.WriteLine($"Mouse {mouse.Name} down at {mouse.Position.X}, {mouse.Position.Y}");
    }

    private static void OnKeyDown(IKeyboard keyboard, Key key, int arg3)
    {
        //Console.WriteLine($"Key down: {key}, {arg3}");
    }
}
