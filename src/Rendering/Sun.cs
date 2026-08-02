using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// A distinguished directional light exposed by an <see cref="IEnvironment"/> (see
/// <see cref="IEnvironment.Sun"/>) — shares <see cref="DirectionalLight"/>'s shape
/// (direction + illuminant) but is deliberately its own type, not a
/// <see cref="DirectionalLight"/> and not folded into <see cref="Scene.Lights"/>: it
/// identifies *the* light source future camera-space effects (lens flare, starburst — not
/// implemented yet) will key off of, and those need to find "the sun" specifically to
/// project it into screen space, not scan a generic light list hoping one entry happens to
/// be it.
///
/// <see cref="Scene"/> has no <c>Sun</c> property of its own — a client reads
/// <c>scene.Environment?.Sun</c> directly each frame (see <see cref="Scene.Environment"/>'s
/// own doc comment for why no ongoing re-sync is ever needed).
/// <see cref="SpectralShadingPass"/> shades it exactly like any
/// <see cref="DirectionalLight"/> in <see cref="Scene.Lights"/> — the distinct type only
/// matters to consumers, like a future lens-flare pass, that need to single it out.
/// </summary>
public sealed class SunLight
{
    public Vector3 DirectionWorld { get; set; }
    public SpectralDistribution Illuminant { get; set; }
}
