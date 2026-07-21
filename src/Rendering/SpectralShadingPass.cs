using System;
using System.Numerics;
using Silk.NET.OpenGL;
using Spectral;

namespace Rendering;

/// <summary>
/// First stage of the spectral shading pipeline skeleton (feature plan: "Spectral shading
/// pipeline skeleton"). Renders <c>mesh</c> into an off-screen <see cref="RenderTarget"/>,
/// evaluating the same per-band Lambertian formula as
/// <see cref="SpectralLambertianShading.Shade"/> once per pixel in the fragment shader —
/// N-band wavelength loop accumulating CIE XYZ, no per-band framebuffers/blending, per the
/// plan's "first cut" scope — and publishes the resulting XYZ texture under
/// <see cref="OutputKey"/> for <see cref="SpectralResolvePass"/> to consume via
/// <see cref="RenderPassContext.GetInput{T}"/>. Owns both the mesh and the render target it
/// was constructed with (disposes them on <see cref="Dispose"/>), per the "a pass owns its
/// resources" rule.
/// </summary>
public sealed class SpectralShadingPass : IRenderPass
{
    public const string OutputKey = "SpectralXyz";

    /// <summary>Vertical field of view of the fixed validation-scene camera, shared with
    /// <see cref="SpectralResolvePass"/> so its per-pixel field-angle (vignetting/lens
    /// dispersion) math stays consistent with the projection actually used to rasterize
    /// the scene.</summary>
    public const float FieldOfViewYRadians = MathF.PI / 4f;

    private readonly GL _gl;
    private readonly Func<GLShaderProgram> _programProvider;
    private readonly GLMesh _mesh;
    private readonly RenderTarget _target;
    private readonly float[] _illuminant;
    private readonly float[] _reflectance;
    private readonly float[] _xBar;
    private readonly float[] _yBar;
    private readonly float[] _zBar;
    private readonly float _bandWidthNm;
    private readonly Vector3 _lightDirectionWorld;
    private double _elapsedSeconds;

    public SpectralShadingPass(
        GL gl,
        Func<GLShaderProgram> programProvider,
        GLMesh mesh,
        RenderTarget target,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution illuminant,
        SpectralDistribution reflectance,
        Vector3 lightDirectionWorld
    )
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _programProvider =
            programProvider ?? throw new ArgumentNullException(nameof(programProvider));
        _mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
        _target = target ?? throw new ArgumentNullException(nameof(target));

        if (cmf.Range != range || illuminant.Range != range || reflectance.Range != range)
            throw new ArgumentException(
                "range, cmf, illuminant and reflectance must share the same SpectralRange."
            );

        _illuminant = ToFloatArray(illuminant);
        _reflectance = ToFloatArray(reflectance);
        _xBar = ToFloatArray(cmf.XBar);
        _yBar = ToFloatArray(cmf.YBar);
        _zBar = ToFloatArray(cmf.ZBar);
        _bandWidthNm = (float)range.BandWidthNm;
        _lightDirectionWorld = Vector3.Normalize(lightDirectionWorld);
    }

    public string Name => "SpectralShading";

    public void Execute(in RenderPassContext context)
    {
        _elapsedSeconds += context.DeltaTimeSeconds;

        _target.Bind();
        _gl.Viewport(0, 0, (uint)_target.Width, (uint)_target.Height);
        _gl.Enable(EnableCap.DepthTest);
        _gl.ClearColor(0f, 0f, 0f, 1f);
        _gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));

        // Slow spin so the sphere isn't a static disc; camera/projection are otherwise
        // fixed — this is a validation scene, not a real camera rig (that's a later step).
        var model = Matrix4x4.CreateRotationY((float)_elapsedSeconds * 0.4f);
        var view = Matrix4x4.CreateLookAt(new Vector3(0f, 0f, 3f), Vector3.Zero, Vector3.UnitY);
        var aspect = _target.Height > 0 ? (float)_target.Width / _target.Height : 1f;
        var projection = CreatePerspectiveGL(FieldOfViewYRadians, aspect, 0.1f, 100f);

        var program = _programProvider();
        program.Use();
        program.SetUniform("uModel", model);
        program.SetUniform("uMvp", model * view * projection);
        program.SetUniform("uLightDirectionWorld", _lightDirectionWorld);
        program.SetUniform("uIlluminant", _illuminant);
        program.SetUniform("uReflectance", _reflectance);
        program.SetUniform("uXBar", _xBar);
        program.SetUniform("uYBar", _yBar);
        program.SetUniform("uZBar", _zBar);
        program.SetUniform("uBandWidthNm", _bandWidthNm);

        _mesh.Bind();
        unsafe
        {
            _gl.DrawElements(
                PrimitiveType.Triangles,
                (uint)_mesh.IndexCount,
                DrawElementsType.UnsignedInt,
                null
            );
        }

        context.SetOutput(OutputKey, _target.Color);
    }

    /// <summary>A standard right-handed OpenGL perspective projection (NDC z in [-1, 1]),
    /// built directly rather than via <see cref="Matrix4x4.CreatePerspectiveFieldOfView"/>
    /// because that helper targets the DirectX/Vulkan [0, 1] depth convention, not GL's.</summary>
    private static Matrix4x4 CreatePerspectiveGL(
        float fovYRadians,
        float aspect,
        float near,
        float far
    )
    {
        var f = 1f / MathF.Tan(fovYRadians / 2f);
        return new Matrix4x4(
            f / aspect,
            0f,
            0f,
            0f,
            0f,
            f,
            0f,
            0f,
            0f,
            0f,
            (far + near) / (near - far),
            -1f,
            0f,
            0f,
            (2f * far * near) / (near - far),
            0f
        );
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
        _mesh.Dispose();
        _target.Dispose();
    }
}
