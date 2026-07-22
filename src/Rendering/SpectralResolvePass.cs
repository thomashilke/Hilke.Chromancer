using System;
using Hilke.Chromancer.Assets;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Second and final stage of the spectral shading pipeline: reads the CIE XYZ texture
/// <see cref="SpectralShadingPass"/> published under <see cref="SpectralShadingPass.OutputKey"/>,
/// draws a fullscreen-covering triangle (generated from <c>gl_VertexID</c> alone, no vertex
/// buffer needed — same trick as the original hot-reload proof-of-concept pass), and
/// resolves each pixel to a display color through the full camera/sensor chain: thin-lens
/// per-band chromatic dispersion, aperture light-gathering + natural vignetting applied to
/// the linear radiometric sample (before tone mapping — see
/// <see cref="ThinLensCamera.SensorExposureGain"/>/<see cref="ThinLensCamera.NaturalVignetting"/>),
/// photon shot noise (<see cref="ThinLensCamera.SensorNoiseAmount"/>, also pre-tonemap —
/// see <see cref="SpectralResolve.ApplySensorNoise"/>), a pluggable tone-map operator, CIE
/// XYZ→linear-sRGB, the sRGB OETF, and finally an ordered dither offset (<see
/// cref="SpectralResolve.Dither"/>) that breaks up the banding a smooth tone-mapped
/// gradient would otherwise show once quantized to the framebuffer's fixed bit depth. See
/// <see cref="SpectralResolve"/>/<see cref="ThinLensCamera"/>/<see cref="ToneMapping"/> for
/// the GL-free reference of the identical per-pixel math. Per the feature plan, this is the
/// only pass that writes the default (window) framebuffer and the only place values become
/// "colors".
///
/// True per-band dispersion would need the shading pass to keep every band separate instead
/// of collapsing them into one accumulated CIE XYZ texture (a bigger architectural change
/// the feature plan explicitly defers — "no per-band framebuffers/blending in the first
/// cut"). This pass instead approximates it the way real-time chromatic-aberration effects
/// usually do: it samples the already-integrated XYZ texture three times, once per
/// representative red/green/blue wavelength (<see cref="SensorPrimaryWavelengths"/>), each
/// at a UV radially warped by <see cref="ThinLensCamera.RadialMagnification"/> for that
/// wavelength, and keeps only the matching output channel from each sample — reproducing
/// the same "different sensor pixel per wavelength" chromatic fringing with three taps
/// instead of the full N-band loop.
/// </summary>
public sealed class SpectralResolvePass : IRenderPass
{
    /// <summary>Shader loaded via <see cref="IShaderService"/>, relative to its shaders
    /// directory. Matches <c>assets/shaders/spectral_resolve.glsl</c>.</summary>
    private const string ShaderRelativePath = "spectral_resolve.glsl";

    private readonly GL _gl;
    private readonly Handle<GLShaderProgram> _program;
    private readonly GLVertexArray _vao;
    private readonly string _inputKey;
    private readonly Camera _camera;
    private readonly Viewport _viewport;

    /// <summary>Elapsed render time in seconds, accumulated from <see
    /// cref="RenderPassContext.DeltaTimeSeconds"/> across every <see cref="Execute"/> call
    /// — fed to the shader as <c>uFrameSeed</c> so its per-pixel hash-based sensor-noise/
    /// dither draws (see <see cref="SpectralResolve.ApplySensorNoise"/>/<see
    /// cref="SpectralResolve.Dither"/> for the GL-free reference math) change every frame
    /// instead of drawing the exact same "random" pattern forever.</summary>
    private double _elapsedSeconds;

    public SpectralResolvePass(
        GL gl,
        IShaderService shaders,
        Camera camera,
        Viewport viewport,
        string inputKey = SpectralShadingPass.OutputKey
    )
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _program = (shaders ?? throw new ArgumentNullException(nameof(shaders))).Load(
            ShaderRelativePath
        );
        _inputKey = inputKey ?? throw new ArgumentNullException(nameof(inputKey));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));
        _viewport = viewport;
        _vao = new GLVertexArray(gl);
    }

    public string Name => "SpectralResolve";

    public void Execute(in RenderPassContext context)
    {
        var xyzTexture = context.GetInput<GLTexture>(_inputKey);

        GLFramebuffer.BindDefault(_gl);
        _gl.Viewport(_viewport.X, _viewport.Y, (uint)_viewport.Width, (uint)_viewport.Height);
        _gl.Disable(EnableCap.DepthTest);

        var (magR, magG, magB) = _camera.Lens.ChannelMagnification();
        var aspect = _viewport.Height > 0 ? (float)_viewport.Width / _viewport.Height : 1f;
        _elapsedSeconds += context.DeltaTimeSeconds;

        var program = _program.Value;
        program.Use();
        xyzTexture.Bind(TextureUnit.Texture0);
        program.SetUniform("uSpectralXyz", 0);
        program.SetUniform("uExposure", (float)_camera.Lens.SensorExposureGain());
        program.SetUniform("uToneMapOperator", (int)_camera.Lens.ToneMapper);
        program.SetUniform(
            "uChannelMagnification",
            new System.Numerics.Vector3((float)magR, (float)magG, (float)magB)
        );
        program.SetUniform("uHalfFovYRadians", _camera.FieldOfViewYRadians * 0.5f);
        program.SetUniform("uAspect", aspect);
        program.SetUniform("uSensorNoiseAmount", (float)_camera.Lens.SensorNoiseAmount);
        program.SetUniform("uDitherAmount", (float)SpectralResolve.DefaultDitherAmount);
        program.SetUniform("uFrameSeed", (float)_elapsedSeconds);

        _vao.Bind();
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
    }

    public void Dispose() => _vao.Dispose();
}
