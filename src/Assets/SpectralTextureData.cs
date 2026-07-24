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

    /// <summary>Optional per-texel linear scale multiplying the sigmoid-reconstructed
    /// spectrum -- populated only for genuinely unbounded illuminant/radiance data fit via
    /// <see cref="Hilke.Chromancer.Spectral.RgbSpectralUpsampling.FitIlluminant"/> (e.g.
    /// <see cref="EnvironmentIrradianceMap"/>/<see cref="EnvironmentSpecularPrefilter"/>'s
    /// HDR overloads), <c>null</c> for ordinary reflectance-domain data (implicit scale of
    /// 1) -- e.g. every <see cref="SpectralImageSource"/> material texture and the LDR
    /// overloads of the environment convolutions above. Length = <c>Width * Height</c>
    /// when present.</summary>
    public float[]? Scales { get; }

    public SpectralTextureData(int width, int height, float[] coefficients, float[]? scales = null)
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
        if (scales != null && scales.Length != width * height)
            throw new ArgumentException(
                $"Expected {width * height} floats (width*height scales), got {scales.Length}.",
                nameof(scales)
            );

        Width = width;
        Height = height;
        Coefficients = coefficients;
        Scales = scales;
    }
}
