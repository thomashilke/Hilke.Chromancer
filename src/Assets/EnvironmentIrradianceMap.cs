using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// GL-free CPU-side convolution of an equirectangular environment map (<see cref="LdrImage"/>)
/// into a small cosine-weighted diffuse-irradiance <see cref="SpectralTextureData"/>. Works
/// entirely in linear-light <c>double</c> (no <see cref="LdrImage"/>/byte round-trip) and
/// reuses <see cref="RgbSpectralUpsampling.Fit"/>/<see cref="RgbSpectralUpsampling.SrgbToLinear"/>
/// directly, same underlying fit <see cref="SpectralImageSource"/> uses for material textures.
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
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);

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

        var coefficients = new float[width * height * 3];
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
                for (var sy = 0; sy < source.Height; sy++)
                {
                    // Equirectangular per-texel solid angle: sin(theta) * dTheta * dPhi.
                    var theta = (sy + 0.5) * Math.PI / source.Height;
                    var solidAngle =
                        Math.Sin(theta)
                        * (Math.PI / source.Height)
                        * (2.0 * Math.PI / source.Width);

                    for (var sx = 0; sx < source.Width; sx++)
                    {
                        var sourceDirection = EquirectangularMapping.UvToDirection(
                            (sx + 0.5) / source.Width,
                            (sy + 0.5) / source.Height
                        );
                        var cosTheta = Vector3.Dot(destDirection, sourceDirection);
                        if (cosTheta <= 0.0)
                            continue;

                        var texel = sy * source.Width + sx;
                        var weight = cosTheta * solidAngle;
                        sumR += sourceR[texel] * weight;
                        sumG += sourceG[texel] * weight;
                        sumB += sourceB[texel] * weight;
                    }
                }

                // Divide by pi: turns the raw hemisphere integral (irradiance) into the
                // "irradiance/pi" term lambertian.glsl multiplies directly by albedo. For a
                // fully white (L=1 everywhere) source this integrates to exactly 1 (integral
                // of cosTheta dOmega over a hemisphere is pi) -- which is why any LDR
                // (<=1 linear) source keeps every result inside RgbSpectralUpsampling.Fit's
                // expected [0,1] domain without extra rescaling.
                var polynomial = RgbSpectralUpsampling.Fit(
                    sumR / Math.PI,
                    sumG / Math.PI,
                    sumB / Math.PI,
                    range,
                    cmf,
                    illuminant
                );

                var destTexel = dy * width + dx;
                coefficients[destTexel * 3 + 0] = (float)polynomial.C0;
                coefficients[destTexel * 3 + 1] = (float)polynomial.C1;
                coefficients[destTexel * 3 + 2] = (float)polynomial.C2;
            }
        }

        return new SpectralTextureData(width, height, coefficients);
    }
}
