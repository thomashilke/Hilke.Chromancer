using Hilke.Chromancer.Rendering;

namespace Hilke.Chromancer.Rendering.Tests;

/// <summary>
/// A GL-free <see cref="IEnvironment"/> test double for tests that only need *some*
/// environment to exercise <see cref="Scene.Environment"/>'s plumbing (e.g. its single-owner
/// guard, or its <see cref="IEnvironment.SkyEntity"/> add/remove wiring) — mirrors
/// <see cref="FakeMaterial"/>'s role for <see cref="IMaterial"/>. Both real implementations
/// (<see cref="ClearSkyEnvironment"/>, <see cref="ImageBasedEnvironment"/>) need a live GL
/// context to build and so, like <see cref="Renderer"/>/the GL resource wrappers, have no
/// automated test of their own -- this fake needs none, since <see cref="IEnvironment"/>
/// itself carries no GL dependency. <see cref="SkyEntity"/> is settable (unlike the real
/// implementations, where it's fixed at construction) purely so a test can control whether
/// this environment has one to exercise both branches of <see cref="Scene.Environment"/>'s
/// setter.
/// </summary>
internal sealed class FakeEnvironment : IEnvironment
{
    public int DisposeCallCount { get; private set; }
    public int UpdateCallCount { get; private set; }

    public EnvironmentLight AmbientLight => null!;
    public SunLight? Sun { get; set; }
    public SceneGeometry? SkyEntity { get; set; }

    public void Update(double deltaTimeSeconds) => UpdateCallCount++;

    public void Dispose() => DisposeCallCount++;
}
