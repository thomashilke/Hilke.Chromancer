using System;
using System.IO;
using StbImageSharp;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// A decoded 8-bit-per-channel RGBA image, sRGB-encoded per convention for on-disk color
/// textures (PNG/JPEG/BMP/... — whatever <c>StbImageSharp</c> supports). GL-free — decoding
/// is pure CPU work — so this is unit-testable without a graphics context;
/// <see cref="SpectralTextureAssetImporter"/> is the thin GL-touching layer built on top,
/// same split as <see cref="GlslShaderSource"/>/<see cref="ShaderAssetImporter"/>.
/// </summary>
public sealed class LdrImage
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>Interleaved RGBA8 pixel data, row-major, top-to-bottom; length =
    /// <c>Width * Height * 4</c>.</summary>
    public byte[] Rgba { get; }

    public LdrImage(int width, int height, byte[] rgba)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        ArgumentNullException.ThrowIfNull(rgba);
        if (rgba.Length != width * height * 4)
            throw new ArgumentException(
                $"Expected {width * height * 4} bytes (width*height*4 RGBA8), got {rgba.Length}.",
                nameof(rgba)
            );

        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public static LdrImage Load(string absolutePath)
    {
        using var stream = File.OpenRead(absolutePath);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        return new LdrImage(image.Width, image.Height, image.Data);
    }
}
