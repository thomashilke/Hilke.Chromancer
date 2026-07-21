using Spectral;

namespace Rendering;

/// <summary>
/// The uniform parameters of the Lambertian material family — the first (and currently only)
/// entry in what will become a family of material types, one per light-interaction model,
/// each paired with its own dedicated fragment shader (the metallic/roughness workflow,
/// Bragg diffraction gratings, thin-film layers, ... are the planned next families). A
/// material family's fragment shader is the actual implementation of its light-interaction
/// model; the family's type here (<see cref="LambertianMaterial"/> today) is just the
/// GL-free bag of uniform parameters that shader reads — for Lambertian, a single flat
/// <see cref="SpectralDistribution"/> reflectance.
///
/// Kept separate from a <see cref="SceneEntity"/>'s geometry
/// (<see cref="SceneEntity.Mesh"/>/<see cref="SceneEntity.Transform"/>) — a mesh describes
/// shape, a material describes how that shape scatters light.
///
/// No common base type/interface across families yet — with only one family implemented,
/// a shared `IMaterial`/BRDF-selection abstraction would be speculative (the repo avoids
/// this kind of premature abstraction elsewhere, e.g. `IRenderPass` staying a flat list
/// instead of a DAG scheduler). Introducing that base, and — just as importantly — the
/// per-material shader dispatch it implies (today's single global
/// `Func&lt;GLShaderProgram&gt;` shading-program provider assumes one shader for every
/// entity in a `View`; a second family needs the shading step to pick the right program per
/// entity's material) is the natural point to do both at once, when the second family lands.
/// </summary>
public sealed class LambertianMaterial
{
    public SpectralDistribution Reflectance { get; set; }

    public LambertianMaterial(SpectralDistribution reflectance)
    {
        Reflectance = reflectance;
    }
}
