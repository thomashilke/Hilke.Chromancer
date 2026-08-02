using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Turns a <see cref="Hilke.Chromancer.Rendering.Scene"/> into pixels: renders it through a
/// <see cref="Hilke.Chromancer.Rendering.Camera"/> into one
/// <see cref="Hilke.Chromancer.Rendering.Viewport"/>-sized sub-rectangle of the default
/// framebuffer. Internally *is* the spectral pipeline (<see cref="SpectralShadingPass"/>,
/// <see cref="LuminanceMeteringPass"/>, then <see cref="CameraOpticsPass"/>/
/// <see cref="SensorPass"/>) — <see cref="Render"/> builds one <see cref="RenderPassContext"/>
/// per call and threads it through each stage in order; callers never construct or see a
/// <see cref="RenderPassContext"/> themselves, that plumbing is entirely this type's own
/// implementation detail.
///
/// This is the "how a scene becomes pixels" seam <see cref="Hilke.Chromancer.Rendering.Renderer"/>
/// deliberately stays out of: <see cref="Hilke.Chromancer.Rendering.Renderer"/> only manages
/// resources/context (window, GL, asset/shader loading) and fires <see cref="Renderer.Frame"/>
/// once per render tick; it is the caller's own <see cref="Renderer.Frame"/> handler that
/// decides which <see cref="View"/>(s) to run against which <see cref="Scene"/>/
/// <see cref="Camera"/> — e.g. a future split view or picture-in-picture would just be one
/// <see cref="View"/> instance rendering two <see cref="Scene"/>/<see cref="Camera"/> pairs
/// into two <see cref="Viewport"/>s, called from the same handler.
///
/// Deliberately does *not* bind a <see cref="Scene"/> or <see cref="Camera"/> at
/// construction: both are supplied fresh to every <see cref="Render"/> call instead, so one
/// <see cref="View"/> (and the GL resources it owns below) can render whichever
/// <see cref="Scene"/>/<see cref="Camera"/> pair the caller passes each frame — the caller
/// already owns both (see <see cref="Renderer.CreateScene"/>/<see cref="Camera.CreateDefault"/>),
/// so this <see cref="View"/> has no reason to hold a second reference to either.
///
/// Owns the off-screen <see cref="RenderTarget"/> sized to <see cref="Viewport"/> — via
/// <see cref="SpectralShadingPass"/>, which owns and disposes the target it is constructed
/// with — and the resolve/metering shaders <see cref="LuminanceMeteringPass"/>/
/// <see cref="CameraOpticsPass"/>/<see cref="SensorPass"/> load through
/// <paramref name="renderer"/>'s <see cref="IShaderService"/>.
/// <see cref="Hilke.Chromancer.Rendering.Scene"/>'s shading materials load their own shaders
/// through that same service (see <see cref="IMaterialFamily{TParameters}"/>), so this pass
/// never resolves a shading shader path itself.
///
/// This <see cref="View"/> always meters its own rendered frame (see
/// <see cref="MeasuredSceneLuminance"/>) but never applies an exposure correction itself —
/// driving <c>Camera.Lens.Exposure</c> toward that measurement is an <see cref="AutoExposure"/>
/// controller's job, owned and driven by the caller (see <see cref="AutoExposure"/>'s own
/// doc comment), the same way a <see cref="TurntableCameraController"/> drives
/// <c>Camera.Transform</c>. A caller with no <see cref="AutoExposure"/> simply never reads
/// <see cref="MeasuredSceneLuminance"/> and keeps whatever static <c>Camera.Lens.Exposure</c>
/// it set.
///
/// Fixed-size for now: <see cref="RenderTarget"/> has no <c>Resize</c> hook yet (see its own
/// doc comment), so <paramref name="viewport"/> must not change after construction; wiring a
/// framebuffer-resize hook through here is real follow-up work, not part of this refactor.
/// </summary>
public sealed class View : IDisposable
{
    private readonly GL _gl;
    private readonly SpectralShadingPass _shadingPass;
    private readonly LuminanceMeteringPass _meteringPass;
    private readonly CameraOpticsPass _cameraOpticsPass;
    private readonly SensorPass _sensorPass;

    public Viewport Viewport { get; }

    /// <summary>This <see cref="View"/>'s most recently rendered frame's metered
    /// scene-referred average luminance (CIE Y, before exposure/tone mapping) — the raw
    /// signal an <see cref="AutoExposure"/> controller consumes via
    /// <see cref="AutoExposure.NextExposure"/>. Updated by every <see cref="Render"/> call;
    /// 0 until the first one.</summary>
    public double MeasuredSceneLuminance { get; private set; }

    /// <param name="renderer">Supplies the GL API instance, shader loading, and CIE
    /// color-matching functions this view renders with — must have already fired
    /// <see cref="Renderer.Loaded"/>.</param>
    /// <param name="viewport">The framebuffer sub-rectangle rendered into. Defaults to
    /// <paramref name="renderer"/>'s current window framebuffer size.</param>
    public View(Renderer renderer, Viewport? viewport = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);

        if (renderer.Gl is not { } gl || renderer.ShaderService is not { } shaders)
            throw new InvalidOperationException(
                "Renderer.Loaded must have fired before constructing a View -- Gl/ShaderService "
                    + "don't exist until the GL context does."
            );

        _gl = gl;
        Viewport =
            viewport
            ?? new Viewport(
                0,
                0,
                renderer.Window.FramebufferSize.X,
                renderer.Window.FramebufferSize.Y
            );

        var target = new RenderTarget(gl, Viewport.Width, Viewport.Height);
        _shadingPass = new SpectralShadingPass(gl, target, renderer.ColorMatchingFunctions);
        _meteringPass = new LuminanceMeteringPass(gl, shaders, Viewport.Width, Viewport.Height);
        _cameraOpticsPass = new CameraOpticsPass(gl, shaders, Viewport);
        _sensorPass = new SensorPass(gl, shaders, Viewport);
    }

    /// <summary>Renders <paramref name="scene"/> through <paramref name="camera"/> into
    /// <see cref="Viewport"/> for one frame: builds this call's own
    /// <see cref="RenderPassContext"/> and threads it through this <see cref="View"/>'s
    /// four fixed internal stages (shading, luminance metering, camera optics, sensor
    /// resolve), then updates <see cref="MeasuredSceneLuminance"/> from the metering
    /// stage's result. Call from a <see cref="Renderer.Frame"/> handler.</summary>
    public void Render(Scene scene, Camera camera, double deltaTimeSeconds)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(camera);

        var context = new RenderPassContext(
            _gl,
            scene,
            camera,
            Viewport.Width,
            Viewport.Height,
            deltaTimeSeconds
        );

        _shadingPass.Execute(context);
        _meteringPass.Execute(context);
        MeasuredSceneLuminance = _meteringPass.MeasuredLuminance;
        _cameraOpticsPass.Execute(context);
        _sensorPass.Execute(context);
    }

    /// <summary>Disposes the owned <see cref="SpectralShadingPass"/> (which in turn disposes
    /// its <see cref="RenderTarget"/>), <see cref="LuminanceMeteringPass"/>, and
    /// <see cref="CameraOpticsPass"/>/<see cref="SensorPass"/>. The shading shaders owned by
    /// each rendered <see cref="Scene"/>'s materials and the resolve shaders owned by the
    /// renderer's <see cref="IShaderService"/> are not disposed here — both are shared,
    /// longer-lived resources this <see cref="View"/> never owned.</summary>
    public void Dispose()
    {
        _shadingPass.Dispose();
        _meteringPass.Dispose();
        _cameraOpticsPass.Dispose();
        _sensorPass.Dispose();
    }
}
