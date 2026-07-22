using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// The sky material family — paired with <c>assets/shaders/sky.glsl</c>, which renders
/// <see cref="Scene.Environment"/>'s unfiltered environment map directly as a visible
/// background rather than only using it for IBL reflections. Intended for a single large
/// sphere entity enclosing the whole scene (camera stays inside it); every fragment then
/// looks up the environment map along the ray from the camera through that fragment. Loads
/// (and hot-reload-tracks) its shader itself via <see cref="IShaderService"/>, same as
/// <see cref="LambertianMaterial"/>/<see cref="MetallicRoughnessMaterial"/>.
///
/// Owning a real <see cref="GLShaderProgram"/> makes this GL-bound — no automated test
/// exists for it; verify by running the app (see <c>AGENTS.md</c>'s Testing &amp; QA
/// section).
/// </summary>
public sealed class SkyMaterial : IMaterialFamily<SkyMaterial.Parameters>
{
    /// <summary>SkyMaterial has no material-specific parameters: every uniform its shader
    /// needs (the environment radiance texture, camera position, CIE color-matching
    /// functions) is already part of the globals <see cref="SpectralShadingPass"/> uploads
    /// to every entity before calling <see cref="BindParameters"/> — see
    /// <see cref="IMaterialFamily{TParameters}"/>'s "shading pipeline contract" doc comment.
    /// Still a distinct marker type, not a special-cased "family with no parameters" escape
    /// hatch, so this family fits the same family/instance split every other family uses.
    /// </summary>
    public readonly record struct Parameters();

    private const string ShaderRelativePath = "sky.glsl";

    private readonly Handle<GLShaderProgram> _programHandle;

    public SkyMaterial(IShaderService shaders)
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
        // No-op: nothing beyond the globals SpectralShadingPass already uploaded.
    }
}
