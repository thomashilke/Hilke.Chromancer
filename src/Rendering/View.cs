using System;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Renders one <see cref="Hilke.Chromancer.Rendering.Scene"/> through one <see cref="Hilke.Chromancer.Rendering.Camera"/> into
/// one <see cref="Hilke.Chromancer.Rendering.Viewport"/>-sized sub-rectangle of the default framebuffer.
/// Internally *is* the two-stage spectral pipeline (<see cref="SpectralShadingPass"/> then
/// <see cref="SpectralResolvePass"/>) that used to be assembled by hand in
/// <c>Program.OnLoad</c> — <see cref="Execute"/> just runs both stages in order against the
/// same <see cref="RenderPassContext"/>, matching the "flat list, no scheduler" style
/// <see cref="RenderPipeline"/> itself uses one level up (a nested <see cref="RenderPipeline"/>
/// of exactly two fixed steps would be overengineering). Implements <see cref="IRenderPass"/>
/// so it drops straight into <see cref="RenderPipeline.AddPass"/>.
///
/// Owns the off-screen <see cref="RenderTarget"/> sized to <see cref="Viewport"/> — via
/// <see cref="SpectralShadingPass"/>, which owns and disposes the target it is constructed
/// with — and the resolve shader <see cref="SpectralResolvePass"/> loads through the supplied
/// <see cref="IShaderService"/>, the same loading path that used to be wired by hand in
/// <c>Program.OnLoad</c>. <see cref="Hilke.Chromancer.Rendering.Scene"/>'s shading materials load their own
/// shaders through that same <see cref="IShaderService"/> (see <see cref="IMaterialFamily{TParameters}"/>),
/// so this pass never resolves a shading shader path itself.
///
/// Fixed-size for now: <see cref="RenderTarget"/> has no <c>Resize</c> hook yet (see its own
/// doc comment), so <see cref="Viewport"/> must not change after construction; wiring a
/// <see cref="RenderHost"/> framebuffer-resize hook through here is real follow-up work, not
/// part of this refactor.
/// </summary>
public sealed class View : IRenderPass
{
    private readonly SpectralShadingPass _shadingPass;
    private readonly SpectralResolvePass _resolvePass;

    public Scene Scene { get; }
    public Camera Camera { get; }
    public Viewport Viewport { get; }

    public View(
        GL gl,
        IShaderService shaders,
        Scene scene,
        Camera camera,
        Viewport viewport,
        ColorMatchingFunctions cmf
    )
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(shaders);
        Scene = scene ?? throw new ArgumentNullException(nameof(scene));
        Camera = camera ?? throw new ArgumentNullException(nameof(camera));
        Viewport = viewport;

        var target = new RenderTarget(gl, viewport.Width, viewport.Height);
        _shadingPass = new SpectralShadingPass(gl, target, scene, camera, cmf);
        _resolvePass = new SpectralResolvePass(gl, shaders, camera, viewport);
    }

    public string Name => "View";

    public void Execute(in RenderPassContext context)
    {
        _shadingPass.Execute(context);
        _resolvePass.Execute(context);
    }

    /// <summary>Disposes the owned <see cref="SpectralShadingPass"/> (which in turn disposes
    /// its <see cref="RenderTarget"/>) and <see cref="SpectralResolvePass"/>. The shading
    /// shaders owned by <see cref="Scene"/>'s materials and the resolve shader owned by the
    /// <see cref="IShaderService"/> passed to this <see cref="View"/> are not disposed here —
    /// both are shared, longer-lived resources owned by whoever constructed them.</summary>
    public void Dispose()
    {
        _shadingPass.Dispose();
        _resolvePass.Dispose();
    }
}
