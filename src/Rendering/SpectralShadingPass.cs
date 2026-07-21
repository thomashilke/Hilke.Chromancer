using System;
using System.Numerics;
using Silk.NET.OpenGL;
using Spectral;

namespace Rendering;

/// <summary>
/// First stage of the spectral shading pipeline skeleton (feature plan: "Spectral shading
/// pipeline skeleton"). Renders every <see cref="Scene.Entities"/> mesh into an off-screen
/// <see cref="RenderTarget"/>, evaluating the same per-band Lambertian formula as
/// <see cref="SpectralLambertianShading.Shade"/> once per pixel in the fragment shader —
/// an outer per-light loop (bounded to <see cref="MaxLights"/>, mirroring the "fixed N, not
/// general" style already used for the inner per-band wavelength loop) accumulating CIE XYZ,
/// no per-band/per-light framebuffers or blending, per the plan's "first cut" scope — and
/// publishes the resulting XYZ texture under <see cref="OutputKey"/> for
/// <see cref="SpectralResolvePass"/> to consume via <see cref="RenderPassContext.GetInput{T}"/>.
/// Owns the render target it was constructed with (disposes it on <see cref="Dispose"/>);
/// <see cref="Scene"/>'s meshes are owned by whoever built the scene, not this pass.
/// </summary>
public sealed class SpectralShadingPass : IRenderPass
{
    public const string OutputKey = "SpectralXyz";

    /// <summary>Kept only as <see cref="SpectralResolvePass"/>'s default-parameter fallback
    /// for its own <c>fieldOfViewYRadians</c> — this pass itself now reads FOV off the
    /// <see cref="Camera"/> it's constructed with via <see cref="Camera.ProjectionMatrix"/>.
    /// Deleted once <see cref="SpectralResolvePass"/> is refactored to take a
    /// <see cref="Camera"/> and read <c>camera.FieldOfViewYRadians</c> directly (plan step
    /// 7), which removes its last reader.</summary>
    public const float FieldOfViewYRadians = MathF.PI / 4f;

    /// <summary>Upper bound on <see cref="Scene.Lights"/> contributions summed per pixel —
    /// matches <c>MAX_LIGHTS</c> in <c>spectral_shading.glsl</c>. Extra lights beyond this
    /// bound are silently dropped, same "fixed N, not general" prototype style already used
    /// for the shader's spectral-band count.</summary>
    private const int MaxLights = 4;

    private readonly GL _gl;
    private readonly Func<GLShaderProgram> _programProvider;
    private readonly RenderTarget _target;
    private readonly Scene _scene;
    private readonly Camera _camera;
    private readonly float[] _xBar;
    private readonly float[] _yBar;
    private readonly float[] _zBar;
    private readonly float _bandWidthNm;

    public SpectralShadingPass(
        GL gl,
        Func<GLShaderProgram> programProvider,
        RenderTarget target,
        Scene scene,
        Camera camera,
        ColorMatchingFunctions cmf
    )
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _programProvider =
            programProvider ?? throw new ArgumentNullException(nameof(programProvider));
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        _camera = camera ?? throw new ArgumentNullException(nameof(camera));

        if (cmf.Range != scene.Range)
            throw new ArgumentException("cmf must share scene's SpectralRange.", nameof(cmf));

        _xBar = ToFloatArray(cmf.XBar);
        _yBar = ToFloatArray(cmf.YBar);
        _zBar = ToFloatArray(cmf.ZBar);
        _bandWidthNm = (float)scene.Range.BandWidthNm;
    }

    public string Name => "SpectralShading";

    public void Execute(in RenderPassContext context)
    {
        _target.Bind();
        _gl.Viewport(0, 0, (uint)_target.Width, (uint)_target.Height);
        _gl.Enable(EnableCap.DepthTest);
        _gl.ClearColor(0f, 0f, 0f, 1f);
        _gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));

        var view = _camera.ViewMatrix();
        var aspect = _target.Height > 0 ? (float)_target.Width / _target.Height : 1f;
        var projection = _camera.ProjectionMatrix(aspect);

        var program = _programProvider();
        program.Use();
        program.SetUniform("uXBar", _xBar);
        program.SetUniform("uYBar", _yBar);
        program.SetUniform("uZBar", _zBar);
        program.SetUniform("uBandWidthNm", _bandWidthNm);

        var lightCount = Math.Min(_scene.Lights.Count, MaxLights);
        program.SetUniform("uLightCount", lightCount);
        for (var i = 0; i < lightCount; i++)
        {
            var light = _scene.Lights[i];
            if (light.Illuminant.Range != _scene.Range)
                throw new InvalidOperationException(
                    "every DirectionalLight.Illuminant must share Scene.Range."
                );

            program.SetUniform(
                $"uLightDirectionWorld[{i}]",
                Vector3.Normalize(light.DirectionWorld)
            );
            program.SetUniform($"uIlluminant[{i}]", ToFloatArray(light.Illuminant));
        }

        foreach (var entity in _scene.Entities)
        {
            if (entity.Material.Reflectance.Range != _scene.Range)
                throw new InvalidOperationException(
                    "every SceneEntity.Material.Reflectance must share Scene.Range."
                );

            var model = entity.Transform.LocalToWorld;
            program.SetUniform("uModel", model);
            program.SetUniform("uMvp", model * view * projection);
            program.SetUniform("uReflectance", ToFloatArray(entity.Material.Reflectance));

            entity.Mesh.Bind();
            unsafe
            {
                _gl.DrawElements(
                    PrimitiveType.Triangles,
                    (uint)entity.Mesh.IndexCount,
                    DrawElementsType.UnsignedInt,
                    null
                );
            }
        }

        context.SetOutput(OutputKey, _target.Color);
    }

    private static float[] ToFloatArray(SpectralDistribution distribution)
    {
        var result = new float[distribution.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = (float)distribution[i];
        return result;
    }

    public void Dispose()
    {
        _target.Dispose();
    }
}
