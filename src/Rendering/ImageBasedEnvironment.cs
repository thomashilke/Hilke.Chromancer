using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// An <see cref="IEnvironment"/> lit purely by an equirectangular image loaded from disk —
/// no procedural sky, no sun (<see cref="Sun"/> is always <see langword="null"/>), no visible
/// background of its own (<see cref="SkyEntity"/> is always <see langword="null"/>); a
/// scene's only illumination is <see cref="AmbientLight"/>'s ambient contribution.
/// Hot-reload-tracked, same as every other file-backed asset the renderer loads — see
/// <see cref="IEnvironment"/>'s own doc comment for how a caller attaches one to a
/// <see cref="Rendering.Scene"/>.
/// </summary>
public sealed class ImageBasedEnvironment : IEnvironment
{
    public EnvironmentLight AmbientLight { get; }

    public SunLight? Sun => null;

    public SceneGeometry? SkyEntity => null;

    internal ImageBasedEnvironment(
        GL gl,
        AssetManager assets,
        string absoluteFilePath,
        SpectralRange range,
        double intensity
    )
    {
        AmbientLight = new EnvironmentLight(gl, assets, absoluteFilePath, range, intensity);
    }

    /// <summary>No-op — an image-based environment has nothing time-varying to do.</summary>
    public void Update(double deltaTimeSeconds) { }

    public void Dispose() => AmbientLight.Dispose();
}
