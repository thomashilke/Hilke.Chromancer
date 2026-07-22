using System.Collections.Generic;
using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// One drawable object in a <see cref="Scene"/>: a mesh, its world placement, and the
/// <see cref="IMaterial"/> describing how it scatters light. <see cref="Mesh"/>
/// stays a plain <see cref="GLMesh"/> rather than <c>Hilke.Chromancer.Assets.Handle&lt;GLMesh&gt;</c> —
/// today's meshes are
/// procedurally generated (<see cref="SphereMeshGenerator"/>), not imported through the
/// hot-reload asset pipeline, so there is no indirection to preserve yet; a hot-reloadable
/// entity would subscribe to <c>Handle&lt;GLMesh&gt;.Reloaded</c> and assign <see cref="Mesh"/>
/// in place, same pattern already used for shader handles. <see cref="Material"/> is typed
/// as the <see cref="IMaterial"/> interface, not a concrete family — see that interface's
/// doc comment for the shading pipeline contract every family's shader must honor.
/// </summary>
public sealed class SceneEntity
{
    public Transform Transform { get; set; } = new();
    public GLMesh Mesh { get; }
    public IMaterial Material { get; set; }

    public SceneEntity(GLMesh mesh, IMaterial material)
    {
        Mesh = mesh;
        Material = material;
    }
}

/// <summary>A single directional light contributing to a <see cref="Scene"/>.</summary>
public sealed class DirectionalLight
{
    public Vector3 DirectionWorld { get; set; }
    public SpectralDistribution Illuminant { get; set; }
}

/// <summary>
/// The data a render result depends on: entities and lights, plus the spectral sampling grid
/// (<see cref="Range"/>) that every entity's material and every light's
/// <see cref="DirectionalLight.Illuminant"/> is expressed against — each <see cref="IMaterial"/>
/// validates its own spectral parameters share it (see <see cref="IMaterial.BindUniforms"/>),
/// the same way <see cref="SpectralShadingPass"/> validates every light's illuminant.
/// Pure data, no GL calls, no pass logic. Deliberately excludes CIE
/// color-matching functions — <c>ColorMatchingFunctions</c> is the standard-observer curve
/// used to integrate spectral radiance into CIE XYZ for display, which describes how the
/// scene is *perceived/rendered*, not what the scene *is*; the same scene renders under any
/// observer/sensor response. That belongs to <c>View</c> (the simulation of light behavior),
/// which owns it alongside the shading/resolve programs. <see cref="Lights"/> is a list from
/// day one, even though today only one directional light exists, so the shading pass can sum
/// contributions instead of hardcoding a single light field. <see cref="Environment"/> is
/// nullable and singular (not a list like <see cref="Lights"/>) — nothing in the shading
/// model blends multiple environment maps; it is the scene-wide optional image-based
/// ambient light.
/// </summary>
public sealed class Scene
{
    public SpectralRange Range { get; }
    public List<SceneEntity> Entities { get; } = new();
    public List<DirectionalLight> Lights { get; } = new();
    public EnvironmentLight? Environment { get; set; }

    public Scene(SpectralRange range)
    {
        Range = range;
    }
}
