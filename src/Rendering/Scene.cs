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
/// No GL calls, no pass logic of its own — it only *holds* references to GL-owned objects
/// built elsewhere (<see cref="SceneEntity.Mesh"/>, <see cref="AmbientLight"/>,
/// <see cref="Environment"/>), never constructs them itself. Deliberately excludes CIE
/// color-matching functions — <c>ColorMatchingFunctions</c> is the standard-observer curve
/// used to integrate spectral radiance into CIE XYZ for display, which describes how the
/// scene is *perceived/rendered*, not what the scene *is*; the same scene renders under any
/// observer/sensor response. That belongs to <c>View</c> (the simulation of light behavior),
/// which owns it alongside the shading/resolve programs. <see cref="Lights"/> is a list from
/// day one, even though today only one directional light exists, so the shading pass can sum
/// contributions instead of hardcoding a single light field. <see cref="AmbientLight"/> is
/// nullable and singular (not a list like <see cref="Lights"/>) — nothing in the shading
/// model blends multiple environment maps; it is the scene-wide optional image-based
/// ambient light a shader samples directly.
///
/// Deliberately independent of <see cref="Rendering.Renderer"/> (which only manages GL
/// resources/context — see its own doc comment), <c>View</c> (which turns a scene into
/// pixels), and <see cref="Rendering.Camera"/> (a separate, unowned value object a
/// <c>View</c> renders a scene through) — a <see cref="Scene"/> exists as its own graph of
/// what is displayed and the geometric relationships between its members, regardless of who
/// eventually looks at it or how. That independence is deliberately future-facing: the
/// geometric queries a real-time renderer needs against a scene — frustum/occlusion culling
/// to skip invisible <see cref="Entities"/>, fitting cascaded shadow-map splits to a given
/// <see cref="Rendering.Camera"/>'s view frustum, spatial acceleration for either — belong on
/// <see cref="Scene"/> (the thing that actually knows where everything is), not on
/// <c>View</c> or <see cref="Rendering.Renderer"/>. Not implemented yet — today's shading
/// pass still iterates <see cref="Entities"/>/<see cref="Lights"/> unconditionally — but this
/// is where that work lands.
/// </summary>
public sealed class Scene
{
    public SpectralRange Range { get; }
    public List<SceneEntity> Entities { get; } = new();
    public List<DirectionalLight> Lights { get; } = new();

    /// <summary>The scene-wide optional image-based ambient light a shading pass samples
    /// directly (<see cref="SpectralShadingPass"/>) — diffuse/specular IBL textures, no
    /// procedural-sky or sun-tracking logic of their own. Written either by this scene's own
    /// <see cref="Environment"/> as it switches modes, or set directly by a caller that wants
    /// image-based lighting without the declarative clear-sky/IBL surface
    /// <see cref="Environment"/> offers (e.g. <c>FurnaceTest.Program</c>'s hand-built white-
    /// furnace/EXR toggle).</summary>
    public EnvironmentLight? AmbientLight { get; set; }

    /// <summary>This scene's declarative environment — what lights it from the outside
    /// (physically simulated clear sky or an image-based environment map; see
    /// <see cref="SceneEnvironment"/>'s own doc comment). <see langword="null"/> until built
    /// via <see cref="Renderer.CreateEnvironment"/>, which attaches the result here — a
    /// <see cref="Scene"/> owns at most one <see cref="SceneEnvironment"/> across its
    /// lifetime, so the caller that built it disposes it through this property (typically
    /// from a <see cref="Renderer.Closing"/> handler), not through a separately tracked
    /// reference of its own. Building one requires a live GL context/shader service that
    /// only <see cref="Rendering.Renderer"/> holds — hence the internal setter — but once
    /// attached, this <see cref="Scene"/> is its canonical owner, not the renderer that built
    /// it. A scene with no environment (e.g. <c>FurnaceTest.Program</c>'s) is exactly as
    /// valid — <see cref="AmbientLight"/> can be set by hand instead.</summary>
    public SceneEnvironment? Environment { get; internal set; }

    public Scene(SpectralRange range)
    {
        Range = range;
    }
}
