using System;
using Hilke.Chromancer.Assets;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// First of the two passes that replaced <c>SpectralResolvePass</c>: every lens/optics
/// phenomenon between <see cref="SpectralShadingPass"/>'s accumulated CIE XYZ texture and a
/// linear, still-HDR RGB image — thin-lens per-band chromatic dispersion, natural (cos^4)
/// vignetting, and (when <see cref="ThinLensCamera.DepthOfField"/> is set) a physically
/// grounded bokeh depth-of-field blur, Dennis Gustafsson's "Bokeh depth of field in a single
/// pass" (voxagon.se, 2018) scatter-as-gather golden-angle spiral. Everything here operates
/// on scene-referred radiometric quantities (unclamped, unexposed, un-tonemapped) — exposure,
/// sensor noise, tone mapping, and the sRGB OETF are <see cref="SensorPass"/>'s job, the
/// second half of the old <c>SpectralResolvePass</c>.
///
/// Runs in two GL sub-stages, each its own fullscreen-triangle draw into its own off-screen,
/// single-sample, non-MSAA target (no MSAA needed for a post-process reading an
/// already-resolved input, same reasoning as <see cref="AutoExposurePass"/>'s log-luminance
/// target):
/// <list type="number">
/// <item>Stage A (<c>dispersion_vignette.glsl</c>): 3-tap red/green/blue dispersion sampling
/// of <see cref="SpectralShadingPass.OutputKey"/> (see <see cref="ThinLensCamera.RadialMagnification"/>),
/// CIE XYZ → linear sRGB, natural vignetting. Its output texture is filtered
/// <c>Linear</c> (every other off-screen target in this codebase is <c>Nearest</c>) because
/// the bokeh stage samples it at fractional pixel offsets along its spiral — bilinear
/// filtering is what makes the resulting bokeh discs look smooth instead of blocky.</item>
/// <item>Stage B (<c>bokeh_depth_of_field.glsl</c>), only when <see cref="Camera"/>.Lens's
/// <see cref="ThinLensCamera.DepthOfField"/> is set: reads Stage A's output plus
/// <see cref="SpectralShadingPass.DepthOutputKey"/>'s resolved depth texture, linearizes
/// hardware depth to a world-space distance, computes a thin-lens circle-of-confusion-based
/// screen-pixel blur radius (<see cref="BokehDepthOfField"/> is the GL-free reference for
/// this stage's per-pixel math), and gathers. When <see cref="ThinLensCamera.DepthOfField"/>
/// is null this stage is skipped entirely (zero extra draw calls) and Stage A's texture is
/// published directly under <see cref="OutputKey"/> — every pixel stays in perfect focus,
/// the pre-existing behavior.</item>
/// </list>
/// </summary>
public sealed class CameraOpticsPass : IRenderPass
{
    private const string DispersionVignetteShaderRelativePath = "dispersion_vignette.glsl";
    private const string BokehShaderRelativePath = "bokeh_depth_of_field.glsl";

    /// <summary>Linear, HDR, un-exposed, un-tonemapped RGB — <see cref="SensorPass"/>'s
    /// input.</summary>
    public const string OutputKey = "CameraOpticsRgb";

    private readonly GL _gl;
    private readonly Handle<GLShaderProgram> _dispersionProgram;
    private readonly Handle<GLShaderProgram> _bokehProgram;
    private readonly GLVertexArray _vao;
    private readonly string _xyzInputKey;
    private readonly string _depthInputKey;
    private readonly Camera _camera;
    private readonly Viewport _viewport;

    private readonly GLTexture _stageATexture;
    private readonly GLFramebuffer _stageAFramebuffer;
    private readonly GLTexture _outputTexture;
    private readonly GLFramebuffer _outputFramebuffer;

    public CameraOpticsPass(
        GL gl,
        IShaderService shaders,
        Camera camera,
        Viewport viewport,
        string xyzInputKey = SpectralShadingPass.OutputKey,
        string depthInputKey = SpectralShadingPass.DepthOutputKey
    )
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        ArgumentNullException.ThrowIfNull(shaders);
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _viewport = viewport;
        _xyzInputKey = xyzInputKey ?? throw new ArgumentNullException(nameof(xyzInputKey));
        _depthInputKey = depthInputKey ?? throw new ArgumentNullException(nameof(depthInputKey));

        _dispersionProgram = shaders.Load(DispersionVignetteShaderRelativePath);
        _bokehProgram = shaders.Load(BokehShaderRelativePath);
        _vao = new GLVertexArray(gl);

        _stageATexture = CreateTarget(gl, viewport, GLEnum.Linear, out _stageAFramebuffer);
        _outputTexture = CreateTarget(gl, viewport, GLEnum.Nearest, out _outputFramebuffer);

        GLFramebuffer.BindDefault(gl);
    }

    private static GLTexture CreateTarget(
        GL gl,
        Viewport viewport,
        GLEnum filter,
        out GLFramebuffer framebuffer
    )
    {
        var texture = new GLTexture(gl);
        unsafe
        {
            texture.SetImage2D(
                viewport.Width,
                viewport.Height,
                InternalFormat.Rgb32f,
                PixelFormat.Rgb,
                PixelType.Float,
                null
            );
        }
        texture.SetParameter(TextureParameterName.TextureMinFilter, (int)filter);
        texture.SetParameter(TextureParameterName.TextureMagFilter, (int)filter);
        texture.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        texture.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);

        framebuffer = new GLFramebuffer(gl);
        framebuffer.AttachColor(0, texture);
        framebuffer.SetDrawBuffers(DrawBufferMode.ColorAttachment0);
        framebuffer.Validate();

        return texture;
    }

    public string Name => "CameraOptics";

    public void Execute(in RenderPassContext context)
    {
        var xyzTexture = context.GetInput<GLTexture>(_xyzInputKey);
        var depthTexture = context.GetInput<GLTexture>(_depthInputKey);

        var (magR, magG, magB) = _camera.Lens.ChannelMagnification();
        var aspect = _viewport.Height > 0 ? (float)_viewport.Width / _viewport.Height : 1f;
        var halfFovY = _camera.FieldOfViewYRadians * 0.5f;

        _stageAFramebuffer.Bind();
        _gl.Viewport(0, 0, (uint)_viewport.Width, (uint)_viewport.Height);
        _gl.Disable(EnableCap.DepthTest);

        var dispersionProgram = _dispersionProgram.Value;
        dispersionProgram.Use();
        xyzTexture.Bind(TextureUnit.Texture0);
        dispersionProgram.SetUniform("uSpectralXyz", 0);
        dispersionProgram.SetUniform(
            "uChannelMagnification",
            new System.Numerics.Vector3((float)magR, (float)magG, (float)magB)
        );
        dispersionProgram.SetUniform("uHalfFovYRadians", halfFovY);
        dispersionProgram.SetUniform("uAspect", aspect);
        _vao.Bind();
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);

        if (_camera.Lens.DepthOfField is { } dof)
        {
            var apertureDiameterWorld = _camera.MillimetersToWorldUnits(
                _camera.Lens.ApertureDiameterMm
            );
            var focusDistanceWorld = _camera.MillimetersToWorldUnits(dof.FocusDistanceMm);

            _outputFramebuffer.Bind();
            _gl.Viewport(0, 0, (uint)_viewport.Width, (uint)_viewport.Height);

            var bokehProgram = _bokehProgram.Value;
            bokehProgram.Use();
            _stageATexture.Bind(TextureUnit.Texture0);
            bokehProgram.SetUniform("uSceneColor", 0);
            depthTexture.Bind(TextureUnit.Texture1);
            bokehProgram.SetUniform("uDepth", 1);
            bokehProgram.SetUniform("uNear", _camera.NearPlane);
            bokehProgram.SetUniform("uFar", _camera.FarPlane);
            bokehProgram.SetUniform("uHalfFovYRadians", halfFovY);
            bokehProgram.SetUniform("uApertureDiameterWorld", apertureDiameterWorld);
            bokehProgram.SetUniform("uFocusDistanceWorld", focusDistanceWorld);
            bokehProgram.SetUniform("uMaxBlurRadiusPixels", (float)dof.MaxBlurRadiusPixels);
            _vao.Bind();
            _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);

            context.SetOutput(OutputKey, _outputTexture);
        }
        else
        {
            context.SetOutput(OutputKey, _stageATexture);
        }
    }

    public void Dispose()
    {
        _vao.Dispose();
        _stageAFramebuffer.Dispose();
        _stageATexture.Dispose();
        _outputFramebuffer.Dispose();
        _outputTexture.Dispose();
    }
}
