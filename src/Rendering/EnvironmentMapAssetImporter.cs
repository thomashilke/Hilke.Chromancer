using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>Both GL textures an <see cref="EnvironmentLight"/> needs, produced by one
/// <see cref="EnvironmentMapAssetImporter.Import"/>/<see cref="EnvironmentMapAssetImporter.BuildFromImage"/>
/// call from one source image.</summary>
public sealed class EnvironmentTextures
{
    public GLTexture Radiance { get; }
    public GLTexture Irradiance { get; }

    public EnvironmentTextures(GLTexture radiance, GLTexture irradiance)
    {
        Radiance = radiance;
        Irradiance = irradiance;
    }
}

/// <summary>
/// Imports one equirectangular environment-map image into the two textures IBL shading
/// needs: a specular radiance texture with an explicit, hand-authored GGX-prefiltered mip
/// chain (<see cref="EnvironmentSpecularPrefilter"/> — level 0 is the exact unfiltered
/// source, levels 1..<see cref="SpecularLevelCount"/>-1 are GGX-convolved at increasing
/// roughness) and a small diffuse-irradiance texture
/// (<see cref="EnvironmentIrradianceMap"/>). Produces both from a single file read/decode —
/// deliberately not two separate <see cref="AssetManager.Load{T}"/> calls, since that keys
/// purely by path and a second call for the same path would silently return the first
/// importer's cached handle (see <see cref="AssetManager.Load{T}"/>'s doc comment).
/// </summary>
public sealed class EnvironmentMapAssetImporter : IAssetImporter<EnvironmentTextures>
{
    // Level 0 = the exact source (SpectralImageSource.Upsample, no blur -- a physically
    // perfect mirror needs no filtering at all). Levels 1-4 = GGX-prefiltered at roughness
    // 0.25/0.5/0.75/1.0, each at half the previous level's resolution (the standard mip
    // pyramid rule, GL-mipmap-complete for any source size: dims = max(1, sourceDim >> level)).
    public const int SpecularLevelCount = 5;
    private const int PrefilterSampleCount = 64;

    private readonly GL _gl;
    private readonly SpectralRange _range;
    private readonly int _irradianceWidth;
    private readonly int _irradianceHeight;

    public EnvironmentMapAssetImporter(
        GL gl,
        SpectralRange? range = null,
        int irradianceWidth = 32,
        int irradianceHeight = 16
    )
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _range = range ?? SpectralRange.Default;
        _irradianceWidth = irradianceWidth;
        _irradianceHeight = irradianceHeight;
    }

    public EnvironmentTextures Import(string absolutePath) =>
        BuildFromImage(LdrImage.Load(absolutePath));

    /// <summary>Builds both IBL textures from an already-decoded <paramref name="image"/> --
    /// the reusable half of <see cref="Import"/>, split out so a procedural source (e.g.
    /// <see cref="AtmosphereEnvironmentImage"/>) can drive the exact same GGX-prefilter/
    /// cosine-convolution pipeline without a file on disk.</summary>
    public EnvironmentTextures BuildFromImage(LdrImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var levels = new SpectralTextureData[SpecularLevelCount];
        levels[0] = SpectralImageSource.Upsample(image, _range);
        for (var level = 1; level < SpecularLevelCount; level++)
        {
            var levelWidth = Math.Max(1, image.Width >> level);
            var levelHeight = Math.Max(1, image.Height >> level);
            var roughness = (double)level / (SpecularLevelCount - 1);
            levels[level] = EnvironmentSpecularPrefilter.Prefilter(
                image,
                levelWidth,
                levelHeight,
                roughness,
                PrefilterSampleCount,
                _range
            );
        }

        var radiance = UploadMipChain(levels);
        var irradianceData = EnvironmentIrradianceMap.Convolve(
            image,
            _irradianceWidth,
            _irradianceHeight,
            _range
        );
        var irradiance = Upload(irradianceData);
        return new EnvironmentTextures(radiance, irradiance);
    }

    private unsafe GLTexture UploadMipChain(SpectralTextureData[] levels)
    {
        var texture = new GLTexture(_gl);
        for (var level = 0; level < levels.Length; level++)
        {
            var data = levels[level];
            fixed (float* pixels = data.Coefficients)
            {
                texture.SetImage2D(
                    data.Width,
                    data.Height,
                    InternalFormat.Rgb32f,
                    PixelFormat.Rgb,
                    PixelType.Float,
                    pixels,
                    level
                );
            }
        }

        ConfigureSampler(texture);
        texture.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.LinearMipmapLinear);
        // Every level 0..SpecularLevelCount-1 was uploaded explicitly above; without this,
        // GL expects the full chain down to 1x1 to consider the texture mipmap-complete, and
        // LinearMipmapLinear sampling on an incomplete texture is undefined (renders black).
        texture.SetParameter(TextureParameterName.TextureMaxLevel, levels.Length - 1);
        return texture;
    }

    private unsafe GLTexture Upload(SpectralTextureData data)
    {
        var texture = new GLTexture(_gl);
        fixed (float* pixels = data.Coefficients)
        {
            texture.SetImage2D(
                data.Width,
                data.Height,
                InternalFormat.Rgb32f,
                PixelFormat.Rgb,
                PixelType.Float,
                pixels
            );
        }

        ConfigureSampler(texture);
        texture.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        return texture;
    }

    private static void ConfigureSampler(GLTexture texture)
    {
        // Repeat on S: equirectangular longitude wraps at u=0/1 (both the mirror-reflection
        // and diffuse-normal samples in the fragment shaders can land near that seam).
        // ClampToEdge on T: latitude does not wrap (poles are edges, not seams).
        texture.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.Repeat);
        texture.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
        texture.SetParameter(TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
    }
}
