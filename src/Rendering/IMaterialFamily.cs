using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// A material *family* — one light-interaction model (<see cref="LambertianMaterial"/> and
/// <see cref="MetallicRoughnessMaterial"/> today; Bragg diffraction gratings, thin-film
/// layers, ... are the planned next ones, see <c>src/Materials</c>) paired with
/// the dedicated fragment shader that implements its BRDF. A family is shared: one instance
/// loads (and hot-reload-tracks) one <see cref="Program"/> via <see cref="IShaderService"/>,
/// and every <see cref="SceneGeometry"/> using that family draws through the same loaded
/// shader. What varies per entity is <typeparamref name="TParameters"/> — the family's own
/// GL-free parameter type (e.g. <see cref="LambertianMaterial.Parameters"/>'s single
/// reflectance) — one *instance* of which each entity supplies via
/// <see cref="MaterialInstance{TParameters}"/>. This is the family/instance split: the
/// family is the shader + the meaning of its parameters; an instance is just a
/// <typeparamref name="TParameters"/> value paired with the family that knows how to bind it.
///
/// Shading pipeline contract: before calling <see cref="BindParameters"/>,
/// <see cref="SpectralShadingPass"/> has already called <see cref="Program"/>'s
/// <see cref="GLShaderProgram.Use"/> and uploaded the globals every family's fragment
/// shader must declare and consume — <c>uModel</c>/<c>uMvp</c> (the entity's transform),
/// <c>uLightCount</c>/<c>uLightDirectionWorld</c>/<c>uIlluminant</c> (<see cref="Scene.Lights"/>),
/// <c>uXBar</c>/<c>uYBar</c>/<c>uZBar</c>/<c>uBandWidthNm</c> (the CIE color-matching
/// functions used to integrate outgoing spectral radiance into the CIE XYZ this pass
/// accumulates), <c>uCameraPositionWorld</c> (the world-space eye position, needed by
/// any family whose BRDF depends on view direction), and the image-based-lighting globals
/// <c>uEnvironmentIrradiance</c>/<c>uEnvironmentRadiance</c>/<c>uHasEnvironment</c>/
/// <c>uEnvironmentIntensity</c>/<c>uEnvironmentMaxLod</c>/<c>uEnvironmentIlluminant</c>
/// (read from <c>Scene.Environment?.AmbientLight</c>),
/// always uploaded — <c>uHasEnvironment</c> is 0 when <c>Scene.Environment?.AmbientLight</c> is
/// null, so a shader that doesn't declare the rest is unaffected; <c>GetUniformLocation</c>
/// returning -1 for an undeclared name makes uploading them unconditionally safe). See
/// <c>assets/shaders/lambertian.glsl</c> and <c>assets/shaders/metallic_roughness.glsl</c>
/// for two families honoring this contract.
/// </summary>
public interface IMaterialFamily<TParameters>
{
    /// <summary>The compiled program implementing this family's light-interaction model.</summary>
    GLShaderProgram Program { get; }

    /// <summary>Uploads <paramref name="parameters"/> — one entity's instance of this
    /// family's parameter set — to <paramref name="program"/>. <paramref name="range"/> is
    /// the owning <see cref="Scene.Range"/>; implementations validate their own spectral
    /// parameters share it before uploading.</summary>
    void BindParameters(GLShaderProgram program, SpectralRange range, in TParameters parameters);
}
