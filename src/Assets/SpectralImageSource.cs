using System;
using System.Collections.Generic;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Decodes a color image (<see cref="LdrImage"/>) and upsamples every texel from sRGB to a
/// smooth reflectance spectrum via <see cref="RgbSpectralUpsampling"/> (Jakob-Hanika),
/// producing a <see cref="SpectralTextureData"/> coefficient buffer. GL-free — testable
/// without a graphics context; <see cref="SpectralTextureAssetImporter"/> is the thin
/// GL-touching layer that uploads the result, same split as
/// <see cref="GlslShaderSource"/>/<see cref="ShaderAssetImporter"/>.
/// </summary>
public static class SpectralImageSource
{
    public static SpectralTextureData Load(string absolutePath, SpectralRange? range = null) =>
        Upsample(LdrImage.Load(absolutePath), range ?? SpectralRange.Default);

    public static SpectralTextureData Upsample(LdrImage image, SpectralRange range)
    {
        ArgumentNullException.ThrowIfNull(image);

        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);

        // Distinct on-disk colors are usually far fewer than pixel count (flat-shaded
        // textures, gradients, ...); caching the per-color Gauss-Newton fit by its packed
        // 8-bit RGB key keeps import time proportional to color variety, not resolution.
        var cache = new Dictionary<int, SigmoidPolynomial>();
        var texelCount = image.Width * image.Height;
        var coefficients = new float[texelCount * 3];

        for (var texel = 0; texel < texelCount; texel++)
        {
            var r = image.Rgba[texel * 4 + 0];
            var g = image.Rgba[texel * 4 + 1];
            var b = image.Rgba[texel * 4 + 2];
            var key = (r << 16) | (g << 8) | b;

            if (!cache.TryGetValue(key, out var polynomial))
            {
                polynomial = RgbSpectralUpsampling.Fit(
                    RgbSpectralUpsampling.SrgbToLinear(r / 255.0),
                    RgbSpectralUpsampling.SrgbToLinear(g / 255.0),
                    RgbSpectralUpsampling.SrgbToLinear(b / 255.0),
                    range,
                    cmf,
                    illuminant
                );
                cache[key] = polynomial;
            }

            coefficients[texel * 3 + 0] = (float)polynomial.C0;
            coefficients[texel * 3 + 1] = (float)polynomial.C1;
            coefficients[texel * 3 + 2] = (float)polynomial.C2;
        }

        return new SpectralTextureData(image.Width, image.Height, coefficients);
    }
}
