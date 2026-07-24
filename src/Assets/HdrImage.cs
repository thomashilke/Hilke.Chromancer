using System;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// A decoded equirectangular environment map in genuine linear-light float RGB — unbounded,
/// not clamped to [0,1], no sRGB encoding — the HDR counterpart to <see cref="LdrImage"/>'s
/// 8-bit sRGB-encoded byte image. Feeds the HDR overloads of <see cref="EnvironmentIrradianceMap"/>/
/// <see cref="EnvironmentSpecularPrefilter"/>/<see cref="HdrImageSource"/>, which fit through
/// <see cref="Hilke.Chromancer.Spectral.RgbSpectralUpsampling.FitIlluminant"/> instead of
/// <see cref="Hilke.Chromancer.Spectral.RgbSpectralUpsampling.Fit"/> so radiance values above
/// 1 (a sky's near-sun glow, the sun disk itself, an emissive surface, ...) survive intact
/// into the resulting <see cref="SpectralTextureData"/> instead of clipping. GL-free.
/// </summary>
public sealed class HdrImage
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>Interleaved linear-light RGB triples, row-major, top-to-bottom; length =
    /// <c>Width * Height * 3</c>.</summary>
    public float[] Rgb { get; }

    public HdrImage(int width, int height, float[] rgb)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        ArgumentNullException.ThrowIfNull(rgb);
        if (rgb.Length != width * height * 3)
            throw new ArgumentException(
                $"Expected {width * height * 3} floats (width*height*3 RGB), got {rgb.Length}.",
                nameof(rgb)
            );

        Width = width;
        Height = height;
        Rgb = rgb;
    }
}
