using System;
using Silk.NET.OpenGL;

namespace Rendering;

/// <summary>
/// Draws a single fullscreen-covering triangle (generated in the vertex shader from
/// <c>gl_VertexID</c>, no vertex buffer needed) using whichever <see cref="GLShaderProgram"/>
/// <c>programProvider</c> currently returns. The provider is re-invoked every frame instead
/// of the program being captured once, so a hot-swapped program — e.g. from
/// <c>Assets.AssetManager</c> reloading a shader imported by
/// <c>Assets.ShaderAssetImporter</c> — takes effect on the very next frame with no pipeline
/// rebuild. This pass does not own the program (whoever owns the <c>Handle&lt;GLShaderProgram&gt;</c>
/// does); it only owns the VAO the draw call needs.
/// </summary>
public sealed class ShaderTrianglePass : IRenderPass
{
    private readonly Func<GLShaderProgram> _programProvider;
    private readonly GLVertexArray _vao;

    public ShaderTrianglePass(GL gl, Func<GLShaderProgram> programProvider)
    {
        _programProvider =
            programProvider ?? throw new ArgumentNullException(nameof(programProvider));
        _vao = new GLVertexArray(gl);
    }

    public string Name => "ShaderTriangle";

    public void Execute(in RenderPassContext context)
    {
        _programProvider().Use();
        _vao.Bind();
        context.Gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
    }

    public void Dispose() => _vao.Dispose();
}
