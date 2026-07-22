using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering.Tests;

/// <summary>
/// A GL-free <see cref="IMaterial"/> test double for tests that only need *some* material
/// on a <see cref="SceneEntity"/> (e.g. exercising <see cref="Scene"/>/<see
/// cref="SceneEntity"/> plumbing) — mirrors <c>Hilke.Chromancer.Assets.Tests.FakeImporter</c>'s role for
/// <c>IAssetImporter&lt;T&gt;</c>. <see cref="Program"/> is never touched by those tests,
/// so it deliberately stays <see langword="null"/>! rather than requiring a real GL
/// context — a real <see cref="LambertianMaterial"/> loads an actual
/// <see cref="GLShaderProgram"/> and so, like <see cref="RenderHost"/>/
/// <see cref="ClearScreenPass"/>/the GL resource wrappers, has no automated test of its own.
/// </summary>
internal sealed class FakeMaterial : IMaterial
{
    public int BindCallCount { get; private set; }

    public GLShaderProgram Program => null!;

    public void Bind(GLShaderProgram program, SpectralRange range) => BindCallCount++;
}
