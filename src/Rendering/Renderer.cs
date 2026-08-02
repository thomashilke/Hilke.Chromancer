using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Spectral;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// The client-facing entry point into the spectral renderer: the one thing a caller
/// instantiates to get a window, a GL context, and a scene it can describe by intent —
/// environment (<see cref="Environment"/>), camera (<see cref="Camera"/>, reasonable
/// defaults already applied), and content (<see cref="AddMeshFromFile"/>/
/// <see cref="AddSphere"/>, named by resource path or procedural shape, never by manually
/// wiring an <c>AssetManager</c>, mesh importer, or material family) — then drive with
/// <see cref="Run"/>. Every low-level manager/service this used to take (<c>AssetManager</c>,
/// <c>AtmosphereGpuBaker</c>, ...) is owned internally; a caller never constructs one
/// directly. Also owns window creation and OpenGL context setup itself (previously a
/// separate <c>RenderHost</c> type) — a second class whose only job was "create the window,
/// forward its frame/closing events" stopped earning its keep once nothing else needed to
/// sit between window creation and this renderer's own setup.
///
/// There is no separate general-purpose multi-pass pipeline here either: a frame is exactly
/// "run <see cref="View"/>" — <see cref="View"/> already sequences its own fixed four
/// internal stages (shading, auto-exposure, optics, sensor resolve), so a caller-visible
/// ordered pass list one level up would just be indirection around a list of one.
///
/// Deliberately does NOT own scene navigation (<see cref="TurntableCameraController"/>,
/// arrow-key sun stepping, ...) — those are interactive, application-specific concerns the
/// caller is better placed to own; see <c>App.Program</c> for the reference wiring around a
/// <see cref="Renderer"/>.
///
/// Lifecycle: construction creates the window immediately, but the GL context (and
/// everything that depends on it — <see cref="Gl"/>, <see cref="ShaderService"/>,
/// <see cref="Environment"/>) only exists once the windowing library has realized the
/// native window, signaled by <see cref="Loaded"/>. Populate <see cref="Scene"/>/
/// <see cref="Camera"/>/<see cref="Environment"/> from a <see cref="Loaded"/> handler, then
/// call <see cref="Run"/> to block on the window's event/frame loop. <see cref="Closing"/>
/// fires once, while the GL context is still alive but about to be torn down — the correct
/// point for a caller to release any of its own GL-owned resources this renderer doesn't
/// already own (e.g. a hand-built <see cref="EnvironmentLight"/> that bypasses
/// <see cref="RendererEnvironment"/>); this renderer's own resources are released
/// automatically at that same point.
/// </summary>
public sealed class Renderer : IDisposable
{
    private readonly string _shadersDirectory;
    private readonly Viewport? _requestedViewport;
    private readonly bool _autoExposureEnabled;

    private int _framebufferWidth;
    private int _framebufferHeight;
    private bool _disposed;

    private AssetManager? _assets;
    private ShaderService? _shaderService;
    private View? _view;

    private GLMesh? _unitSphereMesh;
    private MeshAssetImporter? _meshImporter;
    private LambertianMaterial? _lambertianFamily;
    private MetallicRoughnessMaterial? _metallicRoughnessFamily;

    public IWindow Window { get; }

    /// <summary>The GL API instance. Only valid after <see cref="Loaded"/> has fired
    /// (i.e. after the window's native GL context exists) — <see langword="null"/> before then.</summary>
    public GL? Gl { get; private set; }

    /// <summary>Loads GLSL shader programs by relative path — the seam for building a
    /// custom <see cref="IMaterialFamily{TParameters}"/> beyond
    /// <see cref="CreateLambertianMaterial"/>/<see cref="CreateMetallicRoughnessMaterial"/>
    /// (e.g. <c>FurnaceTest.Program</c>'s own material grid). Only valid after
    /// <see cref="Loaded"/> has fired — <see langword="null"/> before then.</summary>
    public IShaderService? ShaderService => _shaderService;

    /// <summary>The spectral sampling grid every material's spectral parameters and every
    /// light's illuminant must share — see <see cref="Rendering.Scene.Range"/>.</summary>
    public SpectralRange Range { get; }

    /// <summary>The CIE standard-observer curve this renderer integrates spectral radiance
    /// against for display — see <see cref="Rendering.Scene"/>'s doc comment for why this
    /// lives on the renderer/view side rather than on <see cref="Scene"/> itself.</summary>
    public ColorMatchingFunctions ColorMatchingFunctions { get; }

    /// <summary>The entity/light graph <see cref="AddMeshFromFile"/>/<see cref="AddSphere"/>
    /// populate and <see cref="Environment"/> lights. Exposed directly (not hidden behind
    /// more facade methods) since it is already GL-free plain data — see
    /// <see cref="Rendering.Scene"/>'s own doc comment.</summary>
    public Scene Scene { get; }

    /// <summary>The active camera, constructed with reasonable defaults (50mm f/2.8 lens,
    /// N-BK7 glass, ACES tone mapping) — mutate <see cref="Rendering.Camera.Transform"/>/
    /// <see cref="Rendering.Camera.Lens"/> directly, or drive it with a
    /// <see cref="TurntableCameraController"/> the caller owns.</summary>
    public Camera Camera { get; }

    /// <summary>What lights the scene from the outside — clear sky or image-based
    /// lighting. See <see cref="RendererEnvironment"/>. Only valid after <see cref="Loaded"/>
    /// has fired — <see langword="null"/> before then.</summary>
    public RendererEnvironment? Environment { get; private set; }

    /// <summary>Fires once, after the GL context is created and this renderer has finished
    /// its own internal setup (<see cref="Gl"/>, <see cref="ShaderService"/>,
    /// <see cref="Environment"/> all non-null) — the right place for a caller to populate
    /// <see cref="Environment"/>/<see cref="Scene"/>/<see cref="Camera"/> and wire input,
    /// before the first frame renders.</summary>
    public event Action? Loaded;

    /// <summary>Fires once, while the window is about to close but its native GL context is
    /// still alive — the correct point for a caller to release any GL-owned resources it
    /// built itself outside this renderer's own facade methods. This renderer's own
    /// resources (<see cref="View"/>, <see cref="Environment"/>, <see cref="ShaderService"/>,
    /// the shared procedural sphere mesh) are already released by the time this fires.</summary>
    public event Action? Closing;

    /// <param name="options">Window/GL-context creation options, forwarded verbatim to
    /// Silk.NET's windowing layer.</param>
    /// <param name="shadersDirectory">Directory <c>.glsl</c> shader paths resolve against
    /// (e.g. <c>assets/shaders</c>) — the same directory every material/pass loads its
    /// shader from, and where hot-reload watches for edits.</param>
    /// <param name="range">The spectral sampling grid for this renderer's whole scene.
    /// Defaults to <see cref="SpectralRange.Default"/> (the visible spectrum, 32 bands).</param>
    /// <param name="viewport">The framebuffer sub-rectangle rendered into. Defaults to the
    /// window's full framebuffer size (resolved once <see cref="Loaded"/> fires). Fixed for
    /// this renderer's lifetime — see <see cref="View"/>'s doc comment on why it has no
    /// resize hook yet.</param>
    /// <param name="autoExposureEnabled">Whether <see cref="Camera"/>'s exposure is
    /// continuously metered and adjusted toward a standard 18%-gray target (see
    /// <see cref="AutoExposure"/>) — the reasonable default for an interactive scene whose
    /// brightness isn't known ahead of time. Disable it for a scene that seeds its own fixed
    /// exposure instead (e.g. a controlled comparison/diagnostic tool, where a continuously
    /// adapting exposure would mask the differences being compared).</param>
    public Renderer(
        WindowOptions options,
        string shadersDirectory,
        SpectralRange? range = null,
        Viewport? viewport = null,
        bool autoExposureEnabled = true
    )
    {
        ArgumentNullException.ThrowIfNull(shadersDirectory);
        _shadersDirectory = shadersDirectory;
        _requestedViewport = viewport;
        _autoExposureEnabled = autoExposureEnabled;

        Range = range ?? SpectralRange.Default;
        ColorMatchingFunctions = CieObserver.Resample(Range);
        Scene = new Scene(Range);
        Camera = CreateDefaultCamera();

        Silk.NET.Windowing.Sdl.SdlWindowing.RegisterPlatform();
        Silk.NET.Windowing.Sdl.SdlWindowing.Use();

        Window = Silk.NET.Windowing.Window.Create(options);
        Window.Load += OnWindowLoad;
        Window.Render += OnWindowRender;
        Window.FramebufferResize += OnFramebufferResize;
        Window.Closing += OnWindowClosing;
    }

    private static Camera CreateDefaultCamera() =>
        new(
            new ThinLensCamera(
                focalLengthMm: 50.0,
                fNumber: 2.8,
                dispersion: SellmeierGlass.NBk7,
                sensorNoiseAmount: 0.01,
                toneMapper: ToneMapOperator.Aces
            )
        );

    private static AutoExposure CreateDefaultAutoExposure() =>
        new(
            new PidController(
                proportionalGain: 0.03,
                integralGain: 0.005,
                derivativeGain: 0.0,
                outputMin: -0.5,
                outputMax: 0.5
            ),
            targetLuminance: 0.18 * 1.5
        );

    private void OnWindowLoad()
    {
        Gl = Window.CreateOpenGL();
        _framebufferWidth = Window.FramebufferSize.X;
        _framebufferHeight = Window.FramebufferSize.Y;

        _assets = new AssetManager();
        _assets.AssetReloaded += path => Console.WriteLine($"[hot-reload] reloaded: {path}");
        _assets.AssetReloadFailed += (path, ex) =>
            Console.WriteLine($"[hot-reload] FAILED to reload {path}:\n{ex.Message}");

        _shaderService = new ShaderService(Gl, _assets, _shadersDirectory);

        var viewport =
            _requestedViewport ?? new Viewport(0, 0, _framebufferWidth, _framebufferHeight);
        _view = new View(
            Gl,
            _shaderService,
            Scene,
            Camera,
            viewport,
            ColorMatchingFunctions,
            _autoExposureEnabled ? CreateDefaultAutoExposure() : null
        );

        Environment = new RendererEnvironment(
            Gl,
            _shaderService,
            _assets,
            _shadersDirectory,
            Scene,
            Range,
            ColorMatchingFunctions,
            GetOrCreateUnitSphereMesh
        );

        Loaded?.Invoke();
    }

    private void OnWindowRender(double deltaTimeSeconds)
    {
        if (Gl is null || _view is null)
            return;

        var context = new RenderPassContext(
            Gl,
            _framebufferWidth,
            _framebufferHeight,
            deltaTimeSeconds
        );
        _view.Execute(context);
    }

    private void OnFramebufferResize(Vector2D<int> size)
    {
        _framebufferWidth = size.X;
        _framebufferHeight = size.Y;
        Gl?.Viewport(0, 0, (uint)size.X, (uint)size.Y);
    }

    /// <summary>Releases every GL-owned resource this renderer created (see
    /// <see cref="Closing"/>'s doc comment for the shutdown ordering) while the GL context
    /// is still alive, then lets the caller release anything it built itself.</summary>
    private void OnWindowClosing()
    {
        _view?.Dispose();
        Environment?.Dispose();
        _shaderService?.Dispose();
        _unitSphereMesh?.Dispose();

        Closing?.Invoke();
    }

    private void EnsureLoaded()
    {
        if (Gl is null)
            throw new InvalidOperationException(
                "This member requires the GL context to exist -- call it from a "
                    + "Renderer.Loaded handler, not before."
            );
    }

    private GLMesh GetOrCreateUnitSphereMesh()
    {
        EnsureLoaded();

        if (_unitSphereMesh is null)
        {
            var (vertices, indices) = SphereMeshGenerator.Create();
            _unitSphereMesh = new GLMesh(Gl!, vertices, indices);
        }

        return _unitSphereMesh;
    }

    /// <summary>Adds a procedural unit-radius sphere entity, sharing one lazily-built mesh
    /// across every call (spheres are cheap, identical geometry — no reason to duplicate
    /// the GPU buffers). <paramref name="transform"/> defaults to the origin at unit scale
    /// when omitted.</summary>
    public SceneEntity AddSphere(IMaterial material, Transform? transform = null)
    {
        ArgumentNullException.ThrowIfNull(material);

        var entity = new SceneEntity(GetOrCreateUnitSphereMesh(), material);
        if (transform is not null)
            entity.Transform = transform;

        Scene.Entities.Add(entity);
        return entity;
    }

    /// <summary>Adds an entity whose mesh is imported from a 3D model file at
    /// <paramref name="absolutePath"/> (any format <c>Assimp</c> reads — see
    /// <c>AssimpMeshSource</c>), hot-reload-tracked like every other asset this renderer
    /// loads. <paramref name="transform"/> defaults to the origin at unit scale when
    /// omitted.</summary>
    public SceneEntity AddMeshFromFile(
        string absolutePath,
        IMaterial material,
        Transform? transform = null
    )
    {
        ArgumentNullException.ThrowIfNull(absolutePath);
        ArgumentNullException.ThrowIfNull(material);
        EnsureLoaded();

        _meshImporter ??= new MeshAssetImporter(Gl!);
        var mesh = _assets!.Load(absolutePath, _meshImporter).Value;

        var entity = new SceneEntity(mesh, material);
        if (transform is not null)
            entity.Transform = transform;

        Scene.Entities.Add(entity);
        return entity;
    }

    /// <summary>Builds a Lambertian (pure diffuse) material with the given per-band
    /// <paramref name="reflectance"/> — see <see cref="LambertianMaterial"/>. The
    /// underlying shader is loaded once and shared by every material this method returns.</summary>
    public IMaterial CreateLambertianMaterial(SpectralDistribution reflectance)
    {
        EnsureLoaded();
        _lambertianFamily ??= new LambertianMaterial(_shaderService!);
        return new MaterialInstance<LambertianMaterial.Parameters>(
            _lambertianFamily,
            new LambertianMaterial.Parameters(reflectance)
        );
    }

    /// <summary>Builds a glTF-style metallic-roughness material — see
    /// <see cref="MetallicRoughnessMaterial"/> for the full parameter contract (Cook-Torrance
    /// GGX/Beckmann + Schlick-Fresnel when <paramref name="facets"/> is
    /// <see cref="MicrofacetReflectanceType.Specular"/>, Oren-Nayar rough diffuse when
    /// <see cref="MicrofacetReflectanceType.Lambertian"/>). The underlying shader is loaded
    /// once and shared by every material this method returns.</summary>
    public IMaterial CreateMetallicRoughnessMaterial(
        SpectralDistribution baseColor,
        double metallic,
        double roughness,
        bool multiScatterCompensation = false,
        MicrofacetDistributionType distribution = MicrofacetDistributionType.Ggx,
        MicrofacetReflectanceType facets = MicrofacetReflectanceType.Specular
    )
    {
        EnsureLoaded();
        _metallicRoughnessFamily ??= new MetallicRoughnessMaterial(_shaderService!);
        return new MaterialInstance<MetallicRoughnessMaterial.Parameters>(
            _metallicRoughnessFamily,
            new MetallicRoughnessMaterial.Parameters(
                baseColor,
                metallic,
                roughness,
                multiScatterCompensation,
                distribution,
                facets
            )
        );
    }

    /// <summary>Upsamples an sRGB-ish (r,g,b) reflectance/base-color triplet (each typically
    /// in [0,1]) into a full per-band <see cref="SpectralDistribution"/> against this
    /// renderer's own <see cref="Range"/>/<see cref="ColorMatchingFunctions"/> and the CIE
    /// D65 illuminant — the common case for authoring material color without hand-building
    /// a spectrum. See <see cref="Spectral.RgbSpectralUpsampling"/> for the underlying fit.</summary>
    public SpectralDistribution ReflectanceFromRgb(double r, double g, double b) =>
        SpectralDistribution.FromRgb(
            Range,
            ColorMatchingFunctions,
            StandardIlluminants.D65(Range),
            r,
            g,
            b
        );

    /// <summary>A flat per-band reflectance/base-color — every band set to
    /// <paramref name="value"/> — against this renderer's own <see cref="Range"/>.</summary>
    public SpectralDistribution ConstantReflectance(double value) =>
        SpectralDistribution.Constant(Range, value);

    /// <summary>Call once per frame (e.g. from <c>Window.Update</c>) with the frame's delta
    /// time: drains pending hot-reloads and lets <see cref="Environment"/> rebake anything
    /// time-throttled (e.g. the ambient IBL term after the sun moves). Does not itself issue
    /// any GL draw calls — those run once per <c>Window.Render</c> tick automatically, which
    /// requires no further action from the caller.</summary>
    public void Render(double deltaTimeSeconds)
    {
        _assets?.ProcessPendingReloads();
        Environment?.Update(deltaTimeSeconds);
    }

    /// <summary>Blocks, running the window's event/frame loop until it is closed.</summary>
    public void Run() => Window.Run();

    /// <summary>Releases the window/GL-context wrapper objects themselves. Call once,
    /// after <see cref="Run"/> returns — by then the native context is already torn down,
    /// so this only releases managed handles, not live GL state (see <see cref="Closing"/>
    /// for the point resources still need a live context to release).</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Gl?.Dispose();
        Window.Dispose();
    }
}
