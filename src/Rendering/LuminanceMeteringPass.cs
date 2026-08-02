using System;
using Hilke.Chromancer.Assets;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Meters <see cref="SpectralShadingPass"/>'s CIE XYZ output (published under
/// <see cref="SpectralShadingPass.OutputKey"/>) into <see cref="MeasuredLuminance"/> — the
/// fourth of <see cref="View"/>'s four internal stages, run between
/// <see cref="SpectralShadingPass"/> and <see cref="CameraOpticsPass"/>.
///
/// GL-bound metering only: this pass never touches a <see cref="Camera"/> or applies an
/// exposure correction — that control-law decision belongs to <see cref="AutoExposure"/>,
/// a client-owned controller (see its own doc comment, "similar to
/// <see cref="TurntableCameraController"/>") driven from the caller's own per-frame update
/// loop against <see cref="View.MeasuredSceneLuminance"/>, the value this pass produces
/// republished on <see cref="View"/>.
///
/// Metering technique: Reinhard et al. 2002's log-average ("key value") luminance, not a
/// plain arithmetic mean — a scene where a bright sky fills most of the frame (as this
/// renderer's <see cref="AtmosphereSkyTexture"/> background does) has an arithmetic-mean
/// luminance dominated by the sky, which would meter the whole frame far darker than makes
/// sense the moment anything else is in view; log-averaging compresses that dominance the
/// same way human/photographic perception does. Implemented as its own small fullscreen
/// pass (<c>assets/shaders/luminance_log.glsl</c> writes <c>log(luminance)</c> per pixel
/// into a single-channel target) followed by the same "generate the full mip chain, read
/// back only the 1x1 level" trick <see cref="GLTexture.GenerateMipmaps"/>/<see cref="GLTexture.ReadRedTexel"/>
/// document — mip generation IS the box-filter average, computed over log-luminance instead
/// of raw luminance; exponentiating the readback recovers the log-average.
///
/// Owns the small off-screen log-luminance render target and the shader
/// <see cref="IShaderService"/> loads it through — the same "a pass owns its own GL
/// resources" rule <see cref="SpectralShadingPass"/>/<see cref="CameraOpticsPass"/>/<see cref="SensorPass"/>
/// follow.
/// </summary>
public sealed class LuminanceMeteringPass : IRenderPass
{
    private const string ShaderRelativePath = "luminance_log.glsl";

    private readonly GL _gl;
    private readonly string _inputKey;
    private readonly Handle<GLShaderProgram> _program;
    private readonly GLVertexArray _vao;
    private readonly GLTexture _logLuminanceTexture;
    private readonly GLFramebuffer _logLuminanceFramebuffer;
    private readonly int _width;
    private readonly int _height;

    /// <summary>This frame's metered scene-referred average luminance (CIE Y, before
    /// exposure/tone mapping) — see this type's own doc comment for the metering
    /// technique. 0 until the first <see cref="Execute"/> call.</summary>
    public double MeasuredLuminance { get; private set; }

    public LuminanceMeteringPass(
        GL gl,
        IShaderService shaders,
        int width,
        int height,
        string inputKey = SpectralShadingPass.OutputKey
    )
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        ArgumentNullException.ThrowIfNull(shaders);
        _inputKey = inputKey ?? throw new ArgumentNullException(nameof(inputKey));
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(width),
                "width and height must be positive."
            );
        _width = width;
        _height = height;

        _program = shaders.Load(ShaderRelativePath);
        _vao = new GLVertexArray(gl);

        _logLuminanceTexture = new GLTexture(gl);
        unsafe
        {
            _logLuminanceTexture.SetImage2D(
                width,
                height,
                InternalFormat.R32f,
                PixelFormat.Red,
                PixelType.Float,
                null
            );
        }
        _logLuminanceTexture.SetParameter(
            TextureParameterName.TextureMinFilter,
            (int)GLEnum.Nearest
        );
        _logLuminanceTexture.SetParameter(
            TextureParameterName.TextureMagFilter,
            (int)GLEnum.Nearest
        );
        _logLuminanceTexture.SetParameter(
            TextureParameterName.TextureWrapS,
            (int)GLEnum.ClampToEdge
        );
        _logLuminanceTexture.SetParameter(
            TextureParameterName.TextureWrapT,
            (int)GLEnum.ClampToEdge
        );

        _logLuminanceFramebuffer = new GLFramebuffer(gl);
        _logLuminanceFramebuffer.AttachColor(0, _logLuminanceTexture);
        _logLuminanceFramebuffer.SetDrawBuffers(DrawBufferMode.ColorAttachment0);
        _logLuminanceFramebuffer.Validate();
        GLFramebuffer.BindDefault(gl);
    }

    public string Name => "LuminanceMetering";

    public void Execute(in RenderPassContext context)
    {
        var xyzTexture = context.GetInput<GLTexture>(_inputKey);

        _logLuminanceFramebuffer.Bind();
        _gl.Viewport(0, 0, (uint)_width, (uint)_height);
        _gl.Disable(EnableCap.DepthTest);

        var program = _program.Value;
        program.Use();
        xyzTexture.Bind(TextureUnit.Texture0);
        program.SetUniform("uSpectralXyz", 0);

        _vao.Bind();
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);

        _logLuminanceTexture.GenerateMipmaps();
        var largestDimension = Math.Max(_width, _height);
        var smallestLevel = (int)Math.Floor(Math.Log2(Math.Max(largestDimension, 1)));
        var logAverageLuminance = _logLuminanceTexture.ReadRedTexel(smallestLevel);
        MeasuredLuminance = Math.Exp(logAverageLuminance);
    }

    public void Dispose()
    {
        _vao.Dispose();
        _logLuminanceFramebuffer.Dispose();
        _logLuminanceTexture.Dispose();
    }
}
