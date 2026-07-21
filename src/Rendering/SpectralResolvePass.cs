using System;
using Silk.NET.OpenGL;

namespace Rendering;

/// <summary>
/// Second and final stage of the spectral shading pipeline skeleton: reads the CIE XYZ
/// texture <see cref="SpectralShadingPass"/> published under
/// <see cref="SpectralShadingPass.OutputKey"/>, draws a fullscreen-covering triangle
/// (generated from <c>gl_VertexID</c> alone, no vertex buffer needed — same trick as the
/// original hot-reload proof-of-concept pass), and resolves each pixel to a display color:
/// exposure → CIE XYZ→linear-sRGB → sRGB OETF. See <see cref="SpectralResolve"/> for the
/// GL-free reference of the identical per-pixel math. Per the feature plan, this is the
/// only pass that writes the default (window) framebuffer and the only place values become
/// "colors".
/// </summary>
public sealed class SpectralResolvePass : IRenderPass
{
    private readonly GL _gl;
    private readonly Func<GLShaderProgram> _programProvider;
    private readonly GLVertexArray _vao;
    private readonly string _inputKey;
    private readonly float _exposure;

    public SpectralResolvePass(
        GL gl,
        Func<GLShaderProgram> programProvider,
        string inputKey = SpectralShadingPass.OutputKey,
        float exposure = 1f
    )
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _programProvider =
            programProvider ?? throw new ArgumentNullException(nameof(programProvider));
        _inputKey = inputKey ?? throw new ArgumentNullException(nameof(inputKey));
        _exposure = exposure;
        _vao = new GLVertexArray(gl);
    }

    public string Name => "SpectralResolve";

    public void Execute(in RenderPassContext context)
    {
        var xyzTexture = context.GetInput<GLTexture>(_inputKey);

        GLFramebuffer.BindDefault(_gl);
        _gl.Viewport(0, 0, (uint)context.FramebufferWidth, (uint)context.FramebufferHeight);
        _gl.Disable(EnableCap.DepthTest);

        var program = _programProvider();
        program.Use();
        xyzTexture.Bind(TextureUnit.Texture0);
        program.SetUniform("uSpectralXyz", 0);
        program.SetUniform("uExposure", _exposure);

        _vao.Bind();
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
    }

    public void Dispose() => _vao.Dispose();
}
