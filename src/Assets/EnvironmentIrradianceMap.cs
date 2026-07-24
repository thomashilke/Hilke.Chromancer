using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// GL-free CPU-side convolution of an equirectangular environment map
/// (<see cref="LdrImage"/> or <see cref="HdrImage"/>) into a small cosine-weighted
/// diffuse-irradiance <see cref="SpectralTextureData"/>. Works entirely in linear-light
/// <c>double</c> (no <see cref="LdrImage"/>/byte round-trip once decoded) and reuses
/// <see cref="RgbSpectralUpsampling.Fit"/>/<see cref="RgbSpectralUpsampling.FitIlluminant"/>
/// directly -- the same underlying fits <see cref="SpectralImageSource"/>/<see cref="HdrImageSource"/>
/// use for material textures and HDR environment sources respectively.
/// </summary>
public static class EnvironmentIrradianceMap
{
    public static SpectralTextureData Convolve(
        LdrImage source,
        int width,
        int height,
        SpectralRange range
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateDestination(width, height);

        var sourceTexelCount = source.Width * source.Height;
        var sourceR = new double[sourceTexelCount];
        var sourceG = new double[sourceTexelCount];
        var sourceB = new double[sourceTexelCount];
        for (var i = 0; i < sourceTexelCount; i++)
        {
            sourceR[i] = RgbSpectralUpsampling.SrgbToLinear(source.Rgba[i * 4 + 0] / 255.0);
            sourceG[i] = RgbSpectralUpsampling.SrgbToLinear(source.Rgba[i * 4 + 1] / 255.0);
            sourceB[i] = RgbSpectralUpsampling.SrgbToLinear(source.Rgba[i * 4 + 2] / 255.0);
        }

        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var coefficients = new float[width * height * 3];

        ForEachDestinationTexel(
            width,
            height,
            source.Width,
            source.Height,
            sourceR,
            sourceG,
            sourceB,
            (texel, r, g, b) =>
            {
                var polynomial = RgbSpectralUpsampling.Fit(r, g, b, range, cmf, illuminant);
                coefficients[texel * 3 + 0] = (float)polynomial.C0;
                coefficients[texel * 3 + 1] = (float)polynomial.C1;
                coefficients[texel * 3 + 2] = (float)polynomial.C2;
            }
        );

        return new SpectralTextureData(width, height, coefficients);
    }

    /// <summary>HDR counterpart of the <see cref="LdrImage"/> overload above: convolves an
    /// already-linear, unbounded <paramref name="source"/> (no sRGB decode needed) and fits
    /// each result through <see cref="RgbSpectralUpsampling.FitIlluminant"/> instead of
    /// <see cref="RgbSpectralUpsampling.Fit"/>, so a genuinely HDR source's cosine-weighted
    /// irradiance (which can exceed 1, e.g. a bright sky) survives into the returned
    /// <see cref="SpectralTextureData.Scales"/> instead of clipping.</summary>
    public static SpectralTextureData Convolve(
        HdrImage source,
        int width,
        int height,
        SpectralRange range
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateDestination(width, height);

        var sourceTexelCount = source.Width * source.Height;
        var sourceR = new double[sourceTexelCount];
        var sourceG = new double[sourceTexelCount];
        var sourceB = new double[sourceTexelCount];
        for (var i = 0; i < sourceTexelCount; i++)
        {
            sourceR[i] = source.Rgb[i * 3 + 0];
            sourceG[i] = source.Rgb[i * 3 + 1];
            sourceB[i] = source.Rgb[i * 3 + 2];
        }

        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var coefficients = new float[width * height * 3];
        var scales = new float[width * height];

        ForEachDestinationTexel(
            width,
            height,
            source.Width,
            source.Height,
            sourceR,
            sourceG,
            sourceB,
            (texel, r, g, b) =>
            {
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
        );

        return new SpectralTextureData(width, height, coefficients, scales);
    }

    private static void ValidateDestination(int width, int height)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));
    }

    /// <summary>Shared cosine-weighted hemisphere convolution loop: for every destination
    /// texel, sums every source texel weighted by <c>max(0,cosTheta) * solidAngle</c> and
    /// invokes <paramref name="fitDestination"/> with the resulting irradiance/pi triple
    /// (see the divide-by-pi note below) -- the only difference between the
    /// <see cref="LdrImage"/> and <see cref="HdrImage"/> overloads is how that triple is
    /// then turned into a <see cref="SigmoidPolynomial"/>.</summary>
    private static void ForEachDestinationTexel(
        int width,
        int height,
        int sourceWidth,
        int sourceHeight,
        double[] sourceR,
        double[] sourceG,
        double[] sourceB,
        Action<int, double, double, double> fitDestination
    )
    {
        for (var dy = 0; dy < height; dy++)
        {
            for (var dx = 0; dx < width; dx++)
            {
                var destDirection = EquirectangularMapping.UvToDirection(
                    (dx + 0.5) / width,
                    (dy + 0.5) / height
                );

                double sumR = 0.0,
                    sumG = 0.0,
                    sumB = 0.0;
                for (var sy = 0; sy < sourceHeight; sy++)
                {
                    // Equirectangular per-texel solid angle: sin(theta) * dTheta * dPhi.
                    var theta = (sy + 0.5) * Math.PI / sourceHeight;
                    var solidAngle =
                        Math.Sin(theta) * (Math.PI / sourceHeight) * (2.0 * Math.PI / sourceWidth);

                    for (var sx = 0; sx < sourceWidth; sx++)
                    {
                        var sourceDirection = EquirectangularMapping.UvToDirection(
                            (sx + 0.5) / sourceWidth,
                            (sy + 0.5) / sourceHeight
                        );
                        var cosTheta = Vector3.Dot(destDirection, sourceDirection);
                        if (cosTheta <= 0.0)
                            continue;

                        var texel = sy * sourceWidth + sx;
                        var weight = cosTheta * solidAngle;
                        sumR += sourceR[texel] * weight;
                        sumG += sourceG[texel] * weight;
                        sumB += sourceB[texel] * weight;
                    }
                }

                // Divide by pi: turns the raw hemisphere integral (irradiance) into the
                // "irradiance/pi" term lambertian.glsl multiplies directly by albedo. For a
                // fully white (L=1 everywhere) LDR source this integrates to exactly 1
                // (integral of cosTheta dOmega over a hemisphere is pi) -- staying inside
                // RgbSpectralUpsampling.Fit's [0,1] domain without extra rescaling; an HDR
                // source's larger result is exactly what FitIlluminant's Scale is for.
                fitDestination(dy * width + dx, sumR / Math.PI, sumG / Math.PI, sumB / Math.PI);
            }
        }
    }
}
