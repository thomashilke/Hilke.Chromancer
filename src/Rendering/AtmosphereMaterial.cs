using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// The atmosphere material family — paired with <c>assets/shaders/atmosphere.glsl</c>,
/// which renders a baked <see cref="AtmosphereSkyTexture"/> directly as a visible
/// background (same "large enclosing sphere, camera stays inside it" placement the old
/// <c>SkyMaterial</c> used) plus a physically-derived sun disk built from the globally
/// uploaded <c>uLightDirectionWorld[0]</c>/<c>uIlluminant[0]</c> (see
/// <see cref="IMaterialFamily{TParameters}"/>'s "shading pipeline contract" doc comment).
/// Unlike <c>SkyMaterial</c>, this family's one parameter (the baked sky radiance texture)
/// is a genuine per-band radiance array (<c>sampler2DArray</c>), not a Jakob-Hanika sigmoid
/// coefficient texture — no RGB round-trip loss for the procedural sky.
///
/// Loads (and hot-reload-tracks) its shader itself via <see cref="IShaderService"/>, same as
/// <see cref="LambertianMaterial"/>/<see cref="MetallicRoughnessMaterial"/>. Owning a real
/// <see cref="GLShaderProgram"/> makes this GL-bound — no automated test exists for it;
/// verify by running the app (see <c>AGENTS.md</c>'s Testing &amp; QA section).
/// </summary>
public sealed class AtmosphereMaterial : IMaterialFamily<AtmosphereMaterial.Parameters>
{
    /// <summary>One entity's instance of the atmosphere family's parameter set: the baked
    /// sky radiance texture array (owned by whoever built it, e.g. <c>Program</c> —
    /// not by this family or by <see cref="MaterialInstance{TParameters}"/>).</summary>
    public readonly record struct Parameters(GLTexture SkyRadianceTexture);

    private const string ShaderRelativePath = "atmosphere.glsl";

    private readonly Handle<GLShaderProgram> _programHandle;

    public AtmosphereMaterial(IShaderService shaders)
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
        // Texture0/Texture1 are already claimed by Scene.Environment's AmbientLight IBL globals (see
        // SpectralShadingPass.Execute) -- this family doesn't declare those uniforms, so
        // SpectralShadingPass's unconditional uploads to them silently no-op here.
        parameters.SkyRadianceTexture.Bind(TextureUnit.Texture2);
        program.SetUniform("uSkyRadiance", 2);
    }
}
