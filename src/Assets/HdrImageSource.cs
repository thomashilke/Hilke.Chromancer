using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Upsamples every texel of an already-linear <see cref="HdrImage"/> into a
/// <see cref="SpectralTextureData"/> coefficient+scale buffer via
/// <see cref="RgbSpectralUpsampling.FitIlluminant"/> -- the HDR counterpart of
/// <see cref="SpectralImageSource.Upsample"/> (which decodes sRGB bytes and clamps to the
/// [0,1] reflectance domain via <see cref="RgbSpectralUpsampling.Fit"/>). No per-color
/// cache: unlike an 8-bit image's 256^3 possible colors, distinct float radiance values are
/// effectively all unique, so a cache would never hit. GL-free -- <see cref="Rendering.EnvironmentMapAssetImporter"/>
/// is the thin GL-touching layer that uploads the result.
/// </summary>
public static class HdrImageSource
{
    public static SpectralTextureData Upsample(HdrImage image, SpectralRange range)
    {
        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);

        var texelCount = image.Width * image.Height;
        var coefficients = new float[texelCount * 3];
        var scales = new float[texelCount];

        for (var texel = 0; texel < texelCount; texel++)
        {
            var r = image.Rgb[texel * 3 + 0];
            var g = image.Rgb[texel * 3 + 1];
            var b = image.Rgb[texel * 3 + 2];

            var (polynomial, scale) = RgbSpectralUpsampling.FitIlluminant(
                r,
                g,
                b,
                range,
                cmf,
                illuminant
            );

            coefficients[texel * 3 + 0] = (float)polynomial.C0;
            coefficients[texel * 3 + 1] = (float)polynomial.C1;
            coefficients[texel * 3 + 2] = (float)polynomial.C2;
            scales[texel] = (float)scale;
        }

        return new SpectralTextureData(image.Width, image.Height, coefficients, scales);
    }
}
