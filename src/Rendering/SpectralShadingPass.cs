using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// First stage of the spectral shading pipeline skeleton (feature plan: "Spectral shading
/// pipeline skeleton"). Renders every <see cref="Scene.Entities"/> mesh into an off-screen
/// <see cref="RenderTarget"/>, accumulating CIE XYZ per pixel via each entity's own
/// <see cref="IMaterial"/> — an outer per-light loop (bounded to <see cref="MaxLights"/>,
/// folding in <see cref="Scene.Environment"/>'s <see cref="IEnvironment.Sun"/>, when
/// present, alongside <see cref="Scene.Lights"/> —
/// "the scene/view handle the light exposed by the environment, or not" is this explicit
/// extra slot, not implicit list membership; see <see cref="Rendering.SunLight"/>'s own doc
/// comment for why it stays a distinct type instead of just another <see cref="Scene.Lights"/>
/// entry — mirroring the "fixed N, not general" style already used for the inner per-band
/// wavelength loop every material's shader runs) summing light contributions, no
/// per-band/per-light framebuffers or blending, per the plan's "first cut" scope — and
/// publishes the resulting XYZ texture under <see cref="OutputKey"/> for
/// <see cref="CameraOpticsPass"/> to consume via <see cref="RenderPassContext.GetInput{T}"/>.
/// Owns the render target it was constructed with (disposes it on <see cref="Dispose"/>);
/// the <see cref="Scene"/>/<see cref="Camera"/> rendered each call (<see cref="Execute"/>'s
/// <see cref="RenderPassContext.Scene"/>/<see cref="RenderPassContext.Camera"/>) are owned
/// by whoever built them, not this pass — so the same pass instance can render successive
/// frames of the same scene/camera without re-binding either at construction.
///
/// Deliberately ignorant of any specific material family: it never loads a shader itself
/// (each family, an <see cref="IMaterialFamily{TParameters}"/>, loads and owns its own
/// <see cref="GLShaderProgram"/> via <see cref="IShaderService"/>) and switches
/// <see cref="GLShaderProgram.Use"/> per entity, re-uploading the shared globals every
/// family's shader must accept — see <see cref="IMaterialFamily{TParameters}"/>'s "shading
/// pipeline contract" doc comment, including the optional <c>Scene.Environment?.AmbientLight</c>
/// image-based-lighting uniforms (<c>uEnvironmentIrradiance</c>/<c>uEnvironmentRadiance</c>/
/// <c>uHasEnvironment</c>/<c>uEnvironmentIntensity</c>/<c>uEnvironmentMaxLod</c>), always
/// uploaded — <c>uHasEnvironment</c> gates them off when <c>Scene.Environment?.AmbientLight</c> is
/// null. Re-uploading those
/// globals per entity (rather than once per distinct program) is prototype-grade — fine at
/// today's one-entity scale; revisit (e.g. group draws by material) if entity count grows
/// enough for it to matter.
/// </summary>
public sealed class SpectralShadingPass : IRenderPass
{
    public const string OutputKey = "SpectralXyz";
    public const string DepthOutputKey = "SpectralDepth";

    /// <summary>Upper bound on <see cref="Scene.Lights"/>+<c>Scene.Environment?.Sun</c> contributions
    /// summed per pixel —
    /// matches <c>MAX_LIGHTS</c> in every material's fragment shader (e.g.
    /// <c>assets/shaders/lambertian.glsl</c>). Extra lights beyond this bound are silently
    /// dropped, same "fixed N, not general" prototype style already used for the shader's
    /// spectral-band count.</summary>
    private const int MaxLights = 4;

    private readonly GL _gl;
    private readonly RenderTarget _target;
    private readonly ColorMatchingFunctions _cmf;

    // The per-band weight environment-map coefficient textures must be reconstructed
    // against (see RgbSpectralUpsampling.ReferenceIlluminantPerBand's doc comment) --
    // depends only on _cmf/scene.Range, not on anything that changes within one scene, so
    // it's recomputed only when Execute is handed a different Scene instance (identity
    // check below) rather than on every call.
    private Scene? _boundScene;
    private float _bandWidthNm;
    private SpectralDistribution _environmentIlluminant;

    public SpectralShadingPass(GL gl, RenderTarget target, ColorMatchingFunctions cmf)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _cmf = cmf;
    }

    public string Name => "SpectralShading";

    public void Execute(in RenderPassContext context)
    {
        var scene = context.Scene;
        var camera = context.Camera;
        BindScene(scene);

        _target.Bind();
        _gl.Viewport(0, 0, (uint)_target.Width, (uint)_target.Height);
        _gl.Enable(EnableCap.DepthTest);
        _gl.ClearColor(0f, 0f, 0f, 1f);
        _gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));

        var view = camera.ViewMatrix();
        var aspect = _target.Height > 0 ? (float)_target.Width / _target.Height : 1f;
        var projection = camera.ProjectionMatrix(aspect);

        var environment = scene.Environment;
        var sun = environment?.Sun;
        if (sun is not null && sun.Illuminant.Range != scene.Range)
            throw new InvalidOperationException(
                "Scene.Environment.Sun.Illuminant must share Scene.Range."
            );

        var ambientLight = environment?.AmbientLight;

        for (var i = 0; i < scene.Lights.Count; i++)
        {
            if (scene.Lights[i].Illuminant.Range != scene.Range)
                throw new InvalidOperationException(
                    "every DirectionalLight.Illuminant must share Scene.Range."
                );
        }

        var lightCount = Math.Min((sun is not null ? 1 : 0) + scene.Lights.Count, MaxLights);

        foreach (var entity in scene.Entities)
        {
            var program = entity.Material.Program;
            program.Use();

            // Globals every material family's shader must accept -- see IMaterial's
            // shading pipeline contract.
            program.SetUniform("uXBar", _cmf.XBar);
            program.SetUniform("uYBar", _cmf.YBar);
            program.SetUniform("uZBar", _cmf.ZBar);
            program.SetUniform("uBandWidthNm", _bandWidthNm);
            program.SetUniform("uEnvironmentIlluminant", _environmentIlluminant);

            program.SetUniform("uLightCount", lightCount);
            var lightSlot = 0;
            if (sun is not null && lightSlot < lightCount)
            {
                program.SetUniform(
                    $"uLightDirectionWorld[{lightSlot}]",
                    Vector3.Normalize(sun.DirectionWorld)
                );
                program.SetUniform($"uIlluminant[{lightSlot}]", sun.Illuminant);
                lightSlot++;
            }
            for (var i = 0; lightSlot < lightCount; i++, lightSlot++)
            {
                var light = scene.Lights[i];
                program.SetUniform(
                    $"uLightDirectionWorld[{lightSlot}]",
                    Vector3.Normalize(light.DirectionWorld)
                );
                program.SetUniform($"uIlluminant[{lightSlot}]", light.Illuminant);
            }

            if (ambientLight is { } ambient)
            {
                ambient.IrradianceTexture.Bind(TextureUnit.Texture0);
                program.SetUniform("uEnvironmentIrradiance", 0);
                ambient.RadianceTexture.Bind(TextureUnit.Texture1);
                program.SetUniform("uEnvironmentRadiance", 1);
                program.SetUniform("uEnvironmentMaxLod", ambient.MaxLod);
                program.SetUniform("uEnvironmentIntensity", (float)ambient.Intensity);
                program.SetUniform("uHasEnvironment", 1);
            }
            else
            {
                program.SetUniform("uHasEnvironment", 0);
            }

            var model = entity.Transform.LocalToWorld;
            program.SetUniform("uModel", model);
            program.SetUniform("uMvp", model * view * projection);
            program.SetUniform("uCameraPositionWorld", camera.Transform.Position);

            entity.Material.Bind(program, scene.Range);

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

        _target.Resolve();
        context.SetOutput(OutputKey, _target.Color);
        context.SetOutput(DepthOutputKey, _target.Depth);
    }

    private void BindScene(Scene scene)
    {
        if (ReferenceEquals(scene, _boundScene))
            return;

        if (_cmf.Range != scene.Range)
            throw new ArgumentException("cmf must share scene's SpectralRange.", nameof(scene));

        _bandWidthNm = (float)scene.Range.BandWidthNm;
        _environmentIlluminant = RgbSpectralUpsampling.ReferenceIlluminantPerBand(
            scene.Range,
            _cmf
        );
        _boundScene = scene;
    }

    public void Dispose()
    {
        _target.Dispose();
    }
}
