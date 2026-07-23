using System;
using Hilke.Chromancer.Assets;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Second and final stage of the spectral shading pipeline, and the second of the two
/// passes that replaced <c>SpectralResolvePass</c>: reads <see cref="CameraOpticsPass"/>'s
/// linear, still-HDR RGB output (published under <see cref="CameraOpticsPass.OutputKey"/>)
/// and resolves it to a display color through the sensor/image side of the chain — exposure
/// (<see cref="ThinLensCamera.SensorExposureGain"/>), independent per-channel photon shot
/// noise (<see cref="ThinLensCamera.SensorNoiseAmount"/>, see <see cref="SensorResolve.ApplyChannelShotNoise"/>),
/// a pluggable tone-map operator, the sRGB OETF, and finally an ordered dither offset (<see
/// cref="SpectralResolve.Dither"/>, reused unchanged — a pure post-OETF quantization step
/// with no dependency on how the color got there) that breaks up the banding a smooth
/// tone-mapped gradient would otherwise show once quantized to the framebuffer's fixed bit
/// depth. See <see cref="SensorResolve"/>/<see cref="ToneMapping"/> for the GL-free
/// reference of the identical per-pixel math. Per the feature plan, this is the only pass
/// that writes the default (window) framebuffer and the only place values become "colors".
/// </summary>
public sealed class SensorPass : IRenderPass
{
    /// <summary>Shader loaded via <see cref="IShaderService"/>, relative to its shaders
    /// directory. Matches <c>assets/shaders/sensor_resolve.glsl</c>.</summary>
    private const string ShaderRelativePath = "sensor_resolve.glsl";

    private readonly GL _gl;
    private readonly Handle<GLShaderProgram> _program;
    private readonly GLVertexArray _vao;
    private readonly string _inputKey;
    private readonly Camera _camera;
    private readonly Viewport _viewport;

    /// <summary>Elapsed render time in seconds, accumulated from <see
    /// cref="RenderPassContext.DeltaTimeSeconds"/> across every <see cref="Execute"/> call
    /// — fed to the shader as <c>uFrameSeed</c> so its per-pixel hash-based sensor-noise/
    /// dither draws change every frame instead of drawing the exact same "random" pattern
    /// forever.</summary>
    private double _elapsedSeconds;

    public SensorPass(
        GL gl,
        IShaderService shaders,
        Camera camera,
        Viewport viewport,
        string inputKey = CameraOpticsPass.OutputKey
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

    public string Name => "Sensor";

    public void Execute(in RenderPassContext context)
    {
        var sceneColorTexture = context.GetInput<GLTexture>(_inputKey);

        GLFramebuffer.BindDefault(_gl);
        _gl.Viewport(_viewport.X, _viewport.Y, (uint)_viewport.Width, (uint)_viewport.Height);
        _gl.Disable(EnableCap.DepthTest);

        _elapsedSeconds += context.DeltaTimeSeconds;

        var program = _program.Value;
        program.Use();
        sceneColorTexture.Bind(TextureUnit.Texture0);
        program.SetUniform("uSceneColor", 0);
        program.SetUniform("uExposure", (float)_camera.Lens.SensorExposureGain());
        program.SetUniform("uToneMapOperator", (int)_camera.Lens.ToneMapper);
        program.SetUniform("uSensorNoiseAmount", (float)_camera.Lens.SensorNoiseAmount);
        program.SetUniform("uDitherAmount", (float)SpectralResolve.DefaultDitherAmount);
        program.SetUniform("uFrameSeed", (float)_elapsedSeconds);

        _vao.Bind();
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
    }

    public void Dispose() => _vao.Dispose();
}
