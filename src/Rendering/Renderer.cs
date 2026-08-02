using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Spectral;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// The client-facing entry point into the spectral renderer's *resources*: the window, the
/// OpenGL context, hot-reloaded shader/mesh/texture loading, and factory methods for
/// content — geometry (<see cref="CreateMeshFromFile"/>/<see cref="CreateSphereMesh"/>),
/// materials (<see cref="CreateLambertianMaterial"/>/<see cref="CreateMetallicRoughnessMaterial"/>)
/// and environments (<see cref="CreateClearSkyEnvironment"/>/<see cref="CreateImageBasedEnvironment"/>,
/// both implementations of <see cref="IEnvironment"/>) — named by resource path or
/// procedural shape/intent, never by manually wiring an <c>AssetManager</c>, mesh importer,
/// or material family. Also owns window creation and OpenGL context setup itself.
///
/// Deliberately does **not** touch a <see cref="Rendering.Scene"/> anywhere in this factory
/// surface: every <c>Create*</c> method here returns a standalone object (a <see cref="GLMesh"/>,
/// an <see cref="IMaterial"/>, an <see cref="IEnvironment"/>) that a caller assembles into a
/// <see cref="SceneGeometry"/>/<see cref="DirectionalLight"/> and inserts into a scene's own
/// collections (<see cref="Rendering.Scene.Entities"/>/<see cref="Rendering.Scene.Lights"/>) or
/// assigns it to <see cref="Rendering.Scene.Environment"/> itself — this renderer never
/// reaches into a
/// <see cref="Rendering.Scene"/> to mutate it. Nor does it own a <see cref="Rendering.Camera"/>
/// or a <see cref="View"/>: <see cref="Rendering.Scene"/> is *what* is displayed
/// (entities/lights/environment, and — looking ahead — the geometric bookkeeping that
/// belongs with them: frustum culling, cascaded shadow-map projections, ...);
/// <see cref="Rendering.Camera"/> is a plain, GL-free value object nobody in particular owns
/// (construct one with <see cref="Camera.CreateDefault"/>); <see cref="View"/> is *how* a
/// <see cref="Rendering.Scene"/> becomes pixels through a <see cref="Rendering.Camera"/>
/// into a <see cref="Viewport"/>. <see cref="CreateClearSkyEnvironment"/>/
/// <see cref="CreateImageBasedEnvironment"/> only *build* a standalone <see cref="IEnvironment"/>
/// (they need this renderer's live GL context/shader service to do so) — a caller assigns
/// the result to <see cref="Rendering.Scene.Environment"/> itself. A caller constructs
/// scene/camera/view explicitly (see <see cref="CreateScene"/> and <see cref="View"/>'s own
/// constructor) and decides what to render, and through which view(s), from a
/// <see cref="Frame"/> handler — this renderer only supplies the resources they're built
/// from and the per-tick signal to run them.
///
/// Also does NOT own scene navigation (<see cref="TurntableCameraController"/>, arrow-key
/// sun stepping, ...) — those are interactive, application-specific concerns the caller is
/// better placed to own; see <c>App.Program</c> for the reference wiring around a
/// <see cref="Renderer"/>.
///
/// Lifecycle: construction creates the window immediately, but the GL context (and
/// everything that depends on it — <see cref="Gl"/>, <see cref="ShaderService"/>) only
/// exists once the windowing library has realized the native window, signaled by
/// <see cref="Loaded"/>. Build a <see cref="Rendering.Scene"/>/<see cref="Rendering.Camera"/>/
/// <see cref="View"/> and, if needed, a <see cref="Rendering.Scene.Environment"/> (via
/// <see cref="CreateClearSkyEnvironment"/>/<see cref="CreateImageBasedEnvironment"/>,
/// assigned by the caller) from a <see cref="Loaded"/> handler. Every render tick this fires
/// <see cref="Frame"/> (run your <see cref="View"/>(s) here), then <see cref="Overlay"/> —
/// the last opportunity to draw on top of the resolved frame before Silk.NET presents it,
/// e.g. an ImGui debug window (see <c>App.Program</c> for a worked example). Call
/// <see cref="Run"/> to block on the window's event/frame loop. <see cref="Closing"/> fires
/// once, while the GL context is still alive but about to be torn down — the point for a
/// caller to release every GL-owned resource it built itself (every <see cref="View"/>,
/// every <see cref="Rendering.Scene.Environment"/>, ...); this renderer's own resources
/// (shader service, the shared procedural sphere mesh) are released automatically
/// immediately before that.
/// </summary>
public sealed class Renderer : IDisposable
{
    private readonly string _shadersDirectory;

    private bool _disposed;

    private AssetManager? _assets;
    private ShaderService? _shaderService;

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
    /// (e.g. <c>FurnaceTest.Program</c>'s own material grid), or for constructing a
    /// <see cref="View"/> directly. Only valid after <see cref="Loaded"/> has fired —
    /// <see langword="null"/> before then.</summary>
    public IShaderService? ShaderService => _shaderService;

    /// <summary>The spectral sampling grid every <see cref="Rendering.Scene"/> this renderer
    /// creates, every material, and every light's illuminant must share.</summary>
    public SpectralRange Range { get; }

    /// <summary>The CIE standard-observer curve this renderer integrates spectral radiance
    /// against for display — see <see cref="Rendering.Scene"/>'s doc comment for why this
    /// lives on the renderer/view side rather than on <see cref="Rendering.Scene"/> itself.</summary>
    public ColorMatchingFunctions ColorMatchingFunctions { get; }

    /// <summary>Fires once, after the GL context is created and this renderer has finished
    /// its own internal setup (<see cref="Gl"/>/<see cref="ShaderService"/> both non-null) —
    /// the right place for a caller to build its <see cref="Rendering.Scene"/>/
    /// <see cref="Rendering.Camera"/>/<see cref="View"/>, and to build and assign a
    /// <see cref="Rendering.Scene.Environment"/> via <see cref="CreateClearSkyEnvironment"/>/
    /// <see cref="CreateImageBasedEnvironment"/> if the scene needs one, and wire input,
    /// before the first frame renders.</summary>
    public event Action? Loaded;

    /// <summary>Fires once, while the window is about to close but its native GL context is
    /// still alive — the correct point for a caller to release every GL-owned resource it
    /// built itself (<see cref="View"/>, each scene's <see cref="Rendering.Scene.Environment"/>, ...). This
    /// renderer's own resources (shader service, the shared procedural sphere mesh) are
    /// already released by the time this fires.</summary>
    public event Action? Closing;

    /// <summary>Fires once per render tick, after pending asset hot-reloads have been
    /// drained and before <see cref="Overlay"/> — run your <see cref="View"/>(s) here (e.g.
    /// <c>view.Render(scene, camera, deltaTimeSeconds)</c>), with <paramref name="deltaTimeSeconds"/>
    /// (this handler's sole parameter) forwarded straight through. Nothing runs
    /// automatically: a caller with no <see cref="Frame"/> handler gets a window that never
    /// draws anything.</summary>
    public event Action<double>? Frame;

    /// <summary>Fires once per render tick, immediately after <see cref="Frame"/> — the last
    /// opportunity to draw on top of the default framebuffer before Silk.NET presents it
    /// (e.g. an immediate-mode UI overlay). Optional; most scenes need only
    /// <see cref="Frame"/>.</summary>
    public event Action<double>? Overlay;

    /// <param name="options">Window/GL-context creation options, forwarded verbatim to
    /// Silk.NET's windowing layer.</param>
    /// <param name="shadersDirectory">Directory <c>.glsl</c> shader paths resolve against
    /// (e.g. <c>assets/shaders</c>) — the same directory every material/pass loads its
    /// shader from, and where hot-reload watches for edits.</param>
    /// <param name="range">The spectral sampling grid for every <see cref="Rendering.Scene"/>
    /// this renderer creates. Defaults to <see cref="SpectralRange.Default"/> (the visible
    /// spectrum, 32 bands).</param>
    public Renderer(WindowOptions options, string shadersDirectory, SpectralRange? range = null)
    {
        ArgumentNullException.ThrowIfNull(shadersDirectory);
        _shadersDirectory = shadersDirectory;

        Range = range ?? SpectralRange.Default;
        ColorMatchingFunctions = CieObserver.Resample(Range);

        Silk.NET.Windowing.Sdl.SdlWindowing.RegisterPlatform();
        Silk.NET.Windowing.Sdl.SdlWindowing.Use();

        Window = Silk.NET.Windowing.Window.Create(options);
        Window.Load += OnWindowLoad;
        Window.Render += OnWindowRender;
        Window.FramebufferResize += OnFramebufferResize;
        Window.Closing += OnWindowClosing;
    }

    private void OnWindowLoad()
    {
        Gl = Window.CreateOpenGL();

        _assets = new AssetManager();
        _assets.AssetReloaded += path => Console.WriteLine($"[hot-reload] reloaded: {path}");
        _assets.AssetReloadFailed += (path, ex) =>
            Console.WriteLine($"[hot-reload] FAILED to reload {path}:\n{ex.Message}");

        _shaderService = new ShaderService(Gl, _assets, _shadersDirectory);

        Loaded?.Invoke();
    }

    private void OnWindowRender(double deltaTimeSeconds)
    {
        if (Gl is null)
            return;

        // Resource bookkeeping is this renderer's own responsibility -- drain any pending
        // hot-reloads (re-running importer code, re-uploading to GL) before anything this
        // frame reads the resources they replace.
        _assets?.ProcessPendingReloads();

        Frame?.Invoke(deltaTimeSeconds);
        Overlay?.Invoke(deltaTimeSeconds);
    }

    private void OnFramebufferResize(Vector2D<int> size)
    {
        Gl?.Viewport(0, 0, (uint)size.X, (uint)size.Y);
    }

    /// <summary>Releases every GL-owned resource this renderer created (see
    /// <see cref="Closing"/>'s doc comment for the shutdown ordering) while the GL context
    /// is still alive, then lets the caller release anything it built itself.</summary>
    private void OnWindowClosing()
    {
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

    /// <summary>A new, empty scene sharing this renderer's <see cref="Range"/> — the
    /// independent "what is displayed" object a caller populates by hand
    /// (<see cref="Rendering.Scene.Entities"/>.Add/<see cref="Rendering.Scene.Lights"/>.Add/
    /// <see cref="Rendering.Scene.Environment"/>) from geometry/material/environment this
    /// renderer's <c>Create*</c> factories build. GL-free; safe to call even before
    /// <see cref="Loaded"/> fires.</summary>
    public Scene CreateScene() => new(Range);

    /// <summary>The shared unit-radius sphere mesh every call to this method on this
    /// renderer returns — spheres are cheap, identical geometry, no reason to duplicate the
    /// GPU buffers per entity. Build a <see cref="SceneGeometry"/> around the result and add
    /// it to a <see cref="Rendering.Scene.Entities"/> list yourself; this renderer never
    /// touches a <see cref="Rendering.Scene"/>.</summary>
    public GLMesh CreateSphereMesh()
    {
        EnsureLoaded();

        if (_unitSphereMesh is null)
        {
            var (vertices, indices) = SphereMeshGenerator.Create();
            _unitSphereMesh = new GLMesh(Gl!, vertices, indices);
        }

        return _unitSphereMesh;
    }

    /// <summary>Imports a mesh from a 3D model file at <paramref name="absolutePath"/> (any
    /// format <c>Assimp</c> reads — see <c>AssimpMeshSource</c>), hot-reload-tracked like
    /// every other asset this renderer loads. Build a <see cref="SceneGeometry"/> around the
    /// result and add it to a <see cref="Rendering.Scene.Entities"/> list yourself; this
    /// renderer never touches a <see cref="Rendering.Scene"/>.</summary>
    public GLMesh CreateMeshFromFile(string absolutePath)
    {
        ArgumentNullException.ThrowIfNull(absolutePath);
        EnsureLoaded();

        _meshImporter ??= new MeshAssetImporter(Gl!);
        return _assets!.Load(absolutePath, _meshImporter).Value;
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

    /// <summary>Builds a standalone <see cref="ClearSkyEnvironment"/> — an
    /// <see cref="IEnvironment"/> lighting a scene with a physically simulated clear sky,
    /// sun placed from <paramref name="latitudeDegrees"/>/<paramref name="timeOfDayHours"/>
    /// alone (see <see cref="ClearSkyEnvironment"/>'s own doc comment). Needs this
    /// renderer's live GL context/shader service to build, but the result is never attached
    /// to anything — assign it to a scene's own <see cref="Rendering.Scene.Environment"/> and
    /// that setter does the rest (<see cref="IEnvironment.AmbientLight"/>/<see cref="IEnvironment.Sun"/>
    /// read straight off it thereafter, <see cref="ClearSkyEnvironment.SkyEntity"/> added to
    /// <see cref="Rendering.Scene.Entities"/> automatically — see
    /// <see cref="IEnvironment"/>'s own doc comment for the full contract).</summary>
    public ClearSkyEnvironment CreateClearSkyEnvironment(
        double latitudeDegrees,
        double timeOfDayHours,
        double observerHeightMeters = ClearSkyEnvironment.DefaultObserverHeightMeters
    )
    {
        EnsureLoaded();

        return new ClearSkyEnvironment(
            Gl!,
            _shaderService!,
            _assets!,
            _shadersDirectory,
            Range,
            ColorMatchingFunctions,
            CreateSphereMesh,
            latitudeDegrees,
            timeOfDayHours,
            observerHeightMeters
        );
    }

    /// <summary>Builds a standalone <see cref="ImageBasedEnvironment"/> — an
    /// <see cref="IEnvironment"/> lighting a scene purely from an equirectangular image at
    /// <paramref name="absoluteFilePath"/>, no sun (see <see cref="ImageBasedEnvironment"/>'s
    /// own doc comment). Needs this renderer's live GL context/asset manager to build, but
    /// the result is never attached to anything — assign it to a scene's own
    /// <see cref="Rendering.Scene.Environment"/> and its
    /// <see cref="IEnvironment.AmbientLight"/> is read straight off it from then on (see
    /// <see cref="IEnvironment"/>'s own doc comment for the full contract).</summary>
    public ImageBasedEnvironment CreateImageBasedEnvironment(
        string absoluteFilePath,
        double intensity = 1.0
    )
    {
        ArgumentNullException.ThrowIfNull(absoluteFilePath);
        EnsureLoaded();

        return new ImageBasedEnvironment(Gl!, _assets!, absoluteFilePath, Range, intensity);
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
