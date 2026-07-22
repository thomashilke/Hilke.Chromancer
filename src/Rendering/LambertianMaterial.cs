using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// The Lambertian material family — the first (and, until a second family lands, only)
/// <see cref="IMaterialFamily{TParameters}"/>: paired with
/// <c>assets/shaders/lambertian.glsl</c>, the dedicated fragment shader that implements the
/// actual diffuse BRDF (see <see cref="SpectralLambertianShading"/> for the GL-free
/// reference it mirrors). Loads (and hot-reload-tracks) that shader itself via
/// <see cref="IShaderService"/> at construction — <see cref="SpectralShadingPass"/> never
/// resolves a shader path on this family's behalf, which is what lets a second family (e.g.
/// <see cref="MetallicRoughnessMaterial"/>, see <c>src/Materials</c> for the GGX/Smith math
/// it reuses) bring its own shader without touching the pass.
///
/// One <see cref="LambertianMaterial"/> instance is shared by every <see cref="SceneEntity"/>
/// using it (one shader, loaded once); what varies per entity is a <see cref="Parameters"/>
/// value, held by that entity's own <see cref="MaterialInstance{TParameters}"/> — see that
/// type and <see cref="IMaterialFamily{TParameters}"/> for the family/instance split this
/// implements.
///
/// Owning a real <see cref="GLShaderProgram"/> makes this GL-bound, the same as
/// <see cref="RenderHost"/>/<see cref="ClearScreenPass"/>/the GL resource wrappers — no
/// automated test exists for it; verify by running the app (see <c>AGENTS.md</c>'s
/// Testing &amp; QA section). <c>Hilke.Chromancer.Rendering.Tests.FakeMaterial</c> stands in for tests that
/// only need *some* <see cref="IMaterial"/> on an entity.
/// </summary>
public sealed class LambertianMaterial : IMaterialFamily<LambertianMaterial.Parameters>
{
    /// <summary>One entity's instance of the Lambertian family's parameter set: a single
    /// flat per-band reflectance. Kept separate from a <see cref="SceneEntity"/>'s geometry
    /// (<see cref="SceneEntity.Mesh"/>/<see cref="SceneEntity.Transform"/>) — a mesh
    /// describes shape, a material describes how that shape scatters light.</summary>
    public readonly record struct Parameters(SpectralDistribution Reflectance);

    private const string ShaderRelativePath = "lambertian.glsl";

    private readonly Handle<GLShaderProgram> _programHandle;

    public LambertianMaterial(IShaderService shaders)
    {
        ArgumentNullException.ThrowIfNull(shaders);
        _programHandle = shaders.Load(ShaderRelativePath);
    }

    public GLShaderProgram Program => _programHandle.Value;

    public void BindParameters(
        GLShaderProgram program,
        SpectralRange range,
        in Parameters parameters
    )
    {
        if (parameters.Reflectance.Range != range)
            throw new InvalidOperationException(
                "LambertianMaterial.Parameters.Reflectance must share the owning Scene's SpectralRange."
            );

        program.SetUniform("uReflectance", parameters.Reflectance);
    }
}
