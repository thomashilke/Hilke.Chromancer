using System;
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
public sealed class SceneGeometry
{
    public Transform Transform { get; set; } = new();
    public GLMesh Mesh { get; }
    public IMaterial Material { get; set; }

    public SceneGeometry(GLMesh mesh, IMaterial material)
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
/// (<see cref="Range"/>) that every entity's material, every light's
/// <see cref="DirectionalLight.Illuminant"/>, and <see cref="Environment"/>'s
/// <see cref="IEnvironment.Sun"/> (when present) is expressed against — each
/// <see cref="IMaterial"/> validates its own spectral parameters share it (see
/// <see cref="IMaterial.BindUniforms"/>), the same way <see cref="SpectralShadingPass"/>
/// validates every light's illuminant. No GL calls, no pass logic of its own — it only
/// *holds* references to GL-owned objects built elsewhere (<see cref="SceneGeometry.Mesh"/>,
/// <see cref="Environment"/>), never constructs them itself. Deliberately excludes CIE
/// color-matching functions — <c>ColorMatchingFunctions</c> is the standard-observer curve
/// used to integrate spectral radiance into CIE XYZ for display, which describes how the
/// scene is *perceived/rendered*, not what the scene *is*; the same scene renders under any
/// observer/sensor response. That belongs to <c>View</c> (the simulation of light behavior),
/// which owns it alongside the shading/resolve programs. <see cref="Lights"/> is a list from
/// day one, even though today only one directional light exists, so the shading pass can sum
/// contributions instead of hardcoding a single light field.
///
/// <see cref="Environment"/> is this scene's only environment-facing property — there is no
/// separate <c>AmbientLight</c>/<c>Sun</c> a client sets by hand: those live solely on
/// <see cref="IEnvironment"/>, and <see cref="SpectralShadingPass"/> reads
/// <c>Environment?.AmbientLight</c>/<c>Environment?.Sun</c> straight off it each frame (see
/// that pass's own doc comment). <see cref="Environment"/>'s setter *does* do one thing on a
/// client's behalf: it adds/removes <see cref="IEnvironment.SkyEntity"/> (when non-null)
/// to/from <see cref="Entities"/> automatically, since a visible background is exactly the
/// kind of thing that belongs in this scene's own geometry collection — a client never adds
/// or removes it by hand (see the property's own doc comment).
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
    public List<SceneGeometry> Entities { get; } = new();
    public List<DirectionalLight> Lights { get; } = new();

    /// <summary>This scene's declarative environment — what lights it from the outside
    /// (physically simulated clear sky or an image-based environment map; see
    /// <see cref="IEnvironment"/>'s own doc comment). <see langword="null"/> until a
    /// caller builds one via <see cref="Renderer.CreateClearSkyEnvironment"/>/
    /// <see cref="Renderer.CreateImageBasedEnvironment"/> and assigns it here
    /// (<c>scene.Environment = renderer.CreateClearSkyEnvironment(...);</c>) — this renderer
    /// never reaches into a <see cref="Scene"/> itself. This setter is also where
    /// <see cref="IEnvironment.SkyEntity"/> (when non-null) is transparently added to
    /// <see cref="Entities"/> — a client only ever assigns this property, never
    /// <see cref="Entities"/>.Add/Remove for a sky entity by hand. A <see cref="Scene"/> owns
    /// at most one <see cref="IEnvironment"/> at a time; assigning a non-null value while one
    /// is already assigned throws — dispose the old one and set this to
    /// <see langword="null"/> first (which also removes its <see cref="IEnvironment.SkyEntity"/>
    /// from <see cref="Entities"/>, if any). The caller that built it disposes it through this
    /// property (typically from a <see cref="Renderer.Closing"/> handler), not through a
    /// separately tracked reference of its own. A scene with no environment is exactly as
    /// valid; a client with a one-off ambient-only source not covered by
    /// <see cref="ClearSkyEnvironment"/>/<see cref="ImageBasedEnvironment"/> implements its
    /// own tiny <see cref="IEnvironment"/> instead (e.g. <c>FurnaceTest.Program</c>'s
    /// white-furnace/EXR toggle).</summary>
    public IEnvironment? Environment
    {
        get => _environment;
        set
        {
            if (value is not null && _environment is not null)
                throw new InvalidOperationException(
                    "This scene already owns an IEnvironment -- set Environment to null "
                        + "(after disposing the old one) before assigning another."
                );

            if (_environment?.SkyEntity is { } previousSkyEntity)
                Entities.Remove(previousSkyEntity);

            _environment = value;

            if (value?.SkyEntity is { } skyEntity)
                Entities.Add(skyEntity);
        }
    }

    private IEnvironment? _environment;

    public Scene(SpectralRange range)
    {
        Range = range;
    }
}
