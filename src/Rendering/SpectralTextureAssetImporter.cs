using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Imports a color image, upsamples it to a per-texel Jakob-Hanika spectral-reflectance
/// coefficient buffer (see <see cref="SpectralImageSource"/>), and uploads it as a 3-channel
/// float <see cref="GLTexture"/> (RGB32F: one channel per polynomial coefficient). Reload
/// re-runs this exact read+upsample+upload path — the same one used for the initial load —
/// via <see cref="AssetManager"/>, same pattern as <see cref="ShaderAssetImporter"/>.
/// </summary>
public sealed class SpectralTextureAssetImporter : IAssetImporter<GLTexture>
{
    private readonly GL _gl;
    private readonly SpectralRange _range;

    public SpectralTextureAssetImporter(GL gl, SpectralRange? range = null)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _range = range ?? SpectralRange.Default;
    }

    public unsafe GLTexture Import(string absolutePath)
    {
        var data = SpectralImageSource.Load(absolutePath, _range);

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

        // Reflectance coefficients, not colors displayed directly — nearest-neighbor
        // filtering would be equally defensible, but linear keeps mip-free sampling smooth
        // for the (future) spectral shading pass this feeds.
        texture.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        texture.SetParameter(TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
        texture.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        texture.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);

        return texture;
    }
}
