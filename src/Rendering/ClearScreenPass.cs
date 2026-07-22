using System.Numerics;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Trivial first pass: clears the color and depth buffers to a fixed color every frame.
/// Owns no GPU resources, so disposal is a no-op — this exists to prove the
/// window/GL-context/pipeline plumbing works end-to-end before any real content pass exists.
/// </summary>
public sealed class ClearScreenPass : IRenderPass
{
    private readonly Vector4 _color;

    public ClearScreenPass(Vector4 color) => _color = color;

    public string Name => "ClearScreen";

    public void Execute(in RenderPassContext context)
    {
        context.Gl.Viewport(0, 0, (uint)context.FramebufferWidth, (uint)context.FramebufferHeight);
        context.Gl.ClearColor(_color.X, _color.Y, _color.Z, _color.W);
        context.Gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));
    }

    public void Dispose() { }
}
