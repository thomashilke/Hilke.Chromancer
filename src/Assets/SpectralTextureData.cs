using System;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// CPU-side result of upsampling every texel of a color image from sRGB to a Jakob-Hanika
/// <see cref="Hilke.Chromancer.Spectral.SigmoidPolynomial"/> reflectance spectrum (see
/// <see cref="SpectralImageSource"/>). Stored as 3 floats per texel — the polynomial's
/// C0/C1/C2 — the "coefficient texture" layout <see cref="SpectralTextureAssetImporter"/>
/// uploads verbatim; a shader evaluates <c>Sigmoid(C2*x^2 + C1*x + C0)</c> per wavelength
/// band at sample time instead of storing full per-band spectra on the GPU.
/// </summary>
public sealed class SpectralTextureData
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>Interleaved (C0,C1,C2) per texel, row-major, top-to-bottom; length =
    /// <c>Width * Height * 3</c>.</summary>
    public float[] Coefficients { get; }

    public SpectralTextureData(int width, int height, float[] coefficients)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        ArgumentNullException.ThrowIfNull(coefficients);
        if (coefficients.Length != width * height * 3)
            throw new ArgumentException(
                $"Expected {width * height * 3} floats (width*height*3 coefficients), got {coefficients.Length}.",
                nameof(coefficients)
            );

        Width = width;
        Height = height;
        Coefficients = coefficients;
    }
}
