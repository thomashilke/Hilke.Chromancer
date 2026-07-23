using System;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Renders one <see cref="Hilke.Chromancer.Rendering.Scene"/> through one <see cref="Hilke.Chromancer.Rendering.Camera"/> into
/// one <see cref="Hilke.Chromancer.Rendering.Viewport"/>-sized sub-rectangle of the default framebuffer.
/// Internally *is* the spectral pipeline (<see cref="SpectralShadingPass"/>, optionally
/// <see cref="AutoExposurePass"/>, then <see cref="CameraOpticsPass"/>/<see cref="SensorPass"/>)
/// that used to be assembled by hand in <c>Program.OnLoad</c> — <see cref="Execute"/> just
/// runs each stage in order against the same <see cref="RenderPassContext"/>, matching the
/// "flat list, no scheduler" style <see cref="RenderPipeline"/> itself uses one level up (a
/// nested <see cref="RenderPipeline"/> of four fixed steps would be overengineering).
/// Implements <see cref="IRenderPass"/> so it drops straight into
/// <see cref="RenderPipeline.AddPass"/>.
///
/// Owns the off-screen <see cref="RenderTarget"/> sized to <see cref="Viewport"/> — via
/// <see cref="SpectralShadingPass"/>, which owns and disposes the target it is constructed
/// with — and the two resolve shaders <see cref="CameraOpticsPass"/>/<see cref="SensorPass"/>
/// load through the supplied <see cref="IShaderService"/>, the same loading path that used
/// to be wired by hand in <c>Program.OnLoad</c>. <see cref="Hilke.Chromancer.Rendering.Scene"/>'s
/// shading materials load their own shaders through that same <see cref="IShaderService"/>
/// (see <see cref="IMaterialFamily{TParameters}"/>), so this pass never resolves a shading
/// shader path itself.
///
/// <paramref name="autoExposure"/> is optional: supply one to have this <see cref="View"/>
/// continuously meter its own rendered frame and drive <see cref="Camera"/>.Lens's exposure
/// toward it every frame (see <see cref="AutoExposurePass"/>); omit it to keep whatever
/// static <c>Camera.Lens.Exposure</c> the caller set once, unchanged (the pre-auto-exposure
/// behavior — and what every existing test/call site that doesn't pass one still gets).
///
/// Fixed-size for now: <see cref="RenderTarget"/> has no <c>Resize</c> hook yet (see its own
/// doc comment), so <see cref="Viewport"/> must not change after construction; wiring a
/// <see cref="RenderHost"/> framebuffer-resize hook through here is real follow-up work, not
/// part of this refactor.
/// </summary>
public sealed class View : IRenderPass
{
    private readonly SpectralShadingPass _shadingPass;
    private readonly AutoExposurePass? _autoExposurePass;
    private readonly CameraOpticsPass _cameraOpticsPass;
    private readonly SensorPass _sensorPass;

    public Scene Scene { get; }
    public Camera Camera { get; }
    public Viewport Viewport { get; }

    public View(
        GL gl,
        IShaderService shaders,
        Scene scene,
        Camera camera,
        Viewport viewport,
        ColorMatchingFunctions cmf,
        AutoExposure? autoExposure = null
    )
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(shaders);
        Scene = scene ?? throw new ArgumentNullException(nameof(scene));
        Camera = camera ?? throw new ArgumentNullException(nameof(camera));
        Viewport = viewport;

        var target = new RenderTarget(gl, viewport.Width, viewport.Height);
        _shadingPass = new SpectralShadingPass(gl, target, scene, camera, cmf);
        _autoExposurePass = autoExposure is null
            ? null
            : new AutoExposurePass(
                gl,
                shaders,
                camera,
                autoExposure,
                viewport.Width,
                viewport.Height
            );
        _cameraOpticsPass = new CameraOpticsPass(gl, shaders, camera, viewport);
        _sensorPass = new SensorPass(gl, shaders, camera, viewport);
    }

    public string Name => "View";

    public void Execute(in RenderPassContext context)
    {
        _shadingPass.Execute(context);
        _autoExposurePass?.Execute(context);
        _cameraOpticsPass.Execute(context);
        _sensorPass.Execute(context);
    }

    /// <summary>Disposes the owned <see cref="SpectralShadingPass"/> (which in turn disposes
    /// its <see cref="RenderTarget"/>), <see cref="AutoExposurePass"/> if present, and
    /// <see cref="CameraOpticsPass"/>/<see cref="SensorPass"/>. The shading shaders owned by
    /// <see cref="Scene"/>'s materials and the resolve shaders owned by the
    /// <see cref="IShaderService"/> passed to this <see cref="View"/> are not disposed here
    /// — both are shared, longer-lived resources owned by whoever constructed them.</summary>
    public void Dispose()
    {
        _shadingPass.Dispose();
        _autoExposurePass?.Dispose();
        _cameraOpticsPass.Dispose();
        _sensorPass.Dispose();
    }
}
