using System;
using System.IO;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Scene-wide image-based ambient light: exposes the <see cref="RadianceTexture"/>
/// (specular, mip-chain) and <see cref="IrradianceTexture"/> (diffuse)
/// <see cref="SpectralShadingPass"/> binds. Two sources: the file-based constructor loads an
/// equirectangular environment map from disk via <see cref="EnvironmentMapAssetImporter"/>
/// and hot-reload-tracks it (mirroring <see cref="ShaderService"/>'s <c>Load</c>/<c>Dispose</c>
/// pattern exactly: owns its own <see cref="DirectoryWatcher"/>, disposes the superseded
/// <see cref="EnvironmentTextures"/> on <see cref="Handle{T}.Reloaded"/>); the
/// pre-built-textures constructor wraps an already-baked <see cref="EnvironmentTextures"/>
/// (e.g. <see cref="AtmosphereEnvironmentImage"/>'s procedural sky) with no watcher, since a
/// procedural bake has no on-disk file to watch. Both dispose the current
/// <see cref="EnvironmentTextures"/> on <see cref="Dispose"/>.
/// </summary>
public sealed class EnvironmentLight : IDisposable
{
    private readonly DirectoryWatcher? _watcher;
    private readonly Handle<EnvironmentTextures>? _handle;
    private EnvironmentTextures _current;
    private bool _disposed;

    public double Intensity { get; set; }

    public EnvironmentLight(
        GL gl,
        AssetManager assets,
        string absolutePath,
        SpectralRange range,
        double intensity = 1.0
    )
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(absolutePath);
        Intensity = intensity;

        var directory =
            Path.GetDirectoryName(absolutePath)
            ?? throw new ArgumentException(
                "absolutePath must have a containing directory.",
                nameof(absolutePath)
            );
        _watcher = new DirectoryWatcher(assets, directory);

        _handle = assets.Load(absolutePath, new EnvironmentMapAssetImporter(gl, range));
        _current = _handle.Value;
        _handle.Reloaded += textures =>
        {
            _current.Radiance.Dispose();
            _current.Irradiance.Dispose();
            _current = textures;
        };
    }

    /// <summary>Wraps an already-baked <paramref name="textures"/> -- e.g.
    /// <see cref="AtmosphereEnvironmentImage.Bake"/> fed through
    /// <see cref="EnvironmentMapAssetImporter.BuildFromImage(Assets.HdrImage)"/> -- with no hot-reload
    /// watcher, since a procedural bake has no on-disk file to watch.</summary>
    public EnvironmentLight(EnvironmentTextures textures, double intensity = 1.0)
    {
        ArgumentNullException.ThrowIfNull(textures);
        Intensity = intensity;
        _current = textures;
    }

    /// <summary>Swaps in freshly baked <paramref name="textures"/> -- e.g.
    /// <see cref="AtmosphereSunController"/> rebaking the ambient IBL after the sun moves --
    /// disposing the superseded pair. Procedural-bake-only: a file-backed light's textures
    /// are owned by its <see cref="Handle{T}"/> and replaced automatically by hot reload
    /// (see the file-based constructor's <c>Reloaded</c> subscription); calling this on one
    /// of those would leave the handle pointing at a disposed texture.</summary>
    public void ReplaceTextures(EnvironmentTextures textures)
    {
        ArgumentNullException.ThrowIfNull(textures);
        if (_handle is not null)
            throw new InvalidOperationException(
                "ReplaceTextures is only valid on a procedural EnvironmentLight (the "
                    + "pre-built-textures constructor) -- a file-backed light's textures are "
                    + "owned by its Handle<EnvironmentTextures> and replaced by hot reload."
            );

        _current.Radiance.Dispose();
        _current.Irradiance.Dispose();
        _current = textures;
    }

    public GLTexture RadianceTexture => _current.Radiance;
    public GLTexture IrradianceTexture => _current.Irradiance;

    /// <summary>Index of the last valid mip level of <see cref="RadianceTexture"/> — the
    /// fragment shaders' <c>uEnvironmentMaxLod</c>, multiplied by roughness to pick a
    /// blurrier (higher-roughness-prefiltered) level. Fixed by
    /// <see cref="EnvironmentMapAssetImporter.SpecularLevelCount"/>, not derived from texture
    /// dimensions — every level is hand-authored, not GL-auto-generated.</summary>
    public float MaxLod => EnvironmentMapAssetImporter.SpecularLevelCount - 1;

    public void Dispose()
    {
        if (_disposed)
            return;

        _watcher?.Dispose();
        _current.Radiance.Dispose();
        _current.Irradiance.Dispose();
        _disposed = true;
    }
}
