using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// What lights a <see cref="Rendering.Scene"/> from the outside — the common surface both
/// kinds of environment a client can build (<see cref="ClearSkyEnvironment"/>,
/// <see cref="ImageBasedEnvironment"/>) implement. From the <see cref="Rendering.Scene"/>/
/// <see cref="View"/>'s perspective an environment is exactly three things: an ambient
/// <see cref="AmbientLight"/> texture pair every entity's shader samples for diffuse/specular
/// image-based lighting, optionally a <see cref="Sun"/> — the one light source future
/// camera-space effects (lens flare, starburst — not implemented yet) key off of — and
/// optionally a <see cref="SkyEntity"/> — a visible background (e.g. a sky-dome sphere;
/// <see cref="ImageBasedEnvironment"/> has none).
///
/// A caller only ever does <c>scene.Environment = renderer.CreateClearSkyEnvironment(...)</c>
/// (this renderer never reaches into a <see cref="Rendering.Scene"/> to mutate it — same
/// contract every other <c>Renderer.Create*</c> factory follows): <see cref="Rendering.Scene.Environment"/>'s
/// setter does the rest — pulling <see cref="SkyEntity"/> into
/// <see cref="Rendering.Scene.Entities"/> (removing the previous environment's, if any) so a
/// client never touches it directly. <see cref="AmbientLight"/>/<see cref="Sun"/> need no
/// equivalent step: <see cref="Rendering.Scene"/> has no properties of its own for them at
/// all — consumers (<see cref="SpectralShadingPass"/>) read them straight off
/// <see cref="Rendering.Scene.Environment"/> each frame. All three are stable references for
/// the whole lifetime of one environment instance: moving the sun mutates
/// <see cref="Rendering.SunLight.DirectionWorld"/>/<see cref="Rendering.SunLight.Illuminant"/> and swaps
/// <see cref="AmbientLight"/>/<see cref="SkyEntity"/>'s texture in place (see
/// <see cref="EnvironmentLight.ReplaceTextures"/>), none of the three is ever replaced — so
/// nothing ever goes stale and no change-notification mechanism is needed. "Switching mode"
/// (e.g. clear sky to image-based) means building a different environment and reassigning
/// <c>scene.Environment</c>, not mutating a live instance from one kind into the other.
///
/// <see cref="Update"/> is called once per frame regardless of which concrete kind a caller
/// built — a no-op for a kind with nothing time-varying to do (<see cref="ImageBasedEnvironment"/>).
/// </summary>
public interface IEnvironment : IDisposable
{
    /// <summary>This environment's ambient image-based light — diffuse/specular IBL every
    /// entity's shader samples via <see cref="Rendering.Scene.Environment"/>. Never
    /// <see langword="null"/>: every environment kind has one.</summary>
    EnvironmentLight AmbientLight { get; }

    /// <summary><see langword="null"/> when this kind of environment has no directional sun
    /// (e.g. <see cref="ImageBasedEnvironment"/>).</summary>
    SunLight? Sun { get; }

    /// <summary><see langword="null"/> when this kind of environment renders no visible
    /// background of its own (e.g. <see cref="ImageBasedEnvironment"/>). When non-null,
    /// <see cref="Rendering.Scene.Environment"/>'s setter adds/removes it from
    /// <see cref="Rendering.Scene.Entities"/> automatically — a client never adds it by
    /// hand.</summary>
    SceneGeometry? SkyEntity { get; }

    /// <summary>Call once per frame (see <c>App.Program</c> for the reference wiring) — a
    /// no-op unless this environment has a throttled background task to run (e.g.
    /// <see cref="ClearSkyEnvironment"/>'s ambient IBL rebake).</summary>
    void Update(double deltaTimeSeconds);
}
