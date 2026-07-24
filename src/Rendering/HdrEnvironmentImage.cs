using System;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using TinyEXR;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Decodes a real HDR equirectangular environment map (<c>.exr</c>, via
/// <see href="https://www.nuget.org/packages/TinyEXR.NET">TinyEXR.NET</see> -- a pure managed
/// C# port of tinyexr, no native dependency) into an in-memory <see cref="LdrImage"/> usable
/// as an <see cref="EnvironmentLight"/> source through
/// <see cref="EnvironmentMapAssetImporter.BuildFromImage(Assets.LdrImage)"/>. Deliberately
/// tone-maps down to 8-bit sRGB here rather than feeding the EXR's own float data through
/// <see cref="EnvironmentMapAssetImporter.BuildFromImage(Assets.HdrImage)"/>'s genuinely-HDR
/// path (see <see cref="Rendering.EnvironmentTextures"/>'s doc comment): unlike the
/// procedural sky (<see cref="AtmosphereEnvironmentImage"/>), an arbitrary photograph has no
/// physically meaningful absolute radiance scale to preserve, only relative brightness an
/// artist tunes by eye via <see cref="EnvironmentLight.Intensity"/>/<c>uEnvironmentIntensity</c>
/// after the fact -- the tone-mapped 8-bit representation is adequate for that and keeps
/// this path's exposure/tonemap knobs meaningful.
///
/// Downsamples in linear light before tone mapping (box filter) -- the same reason
/// <see cref="AtmosphereEnvironmentImage"/> bakes at a small fixed resolution rather than the
/// full source size: it bounds the number of distinct RGB8 colors
/// <see cref="Assets.SpectralImageSource.Upsample"/> has to Jakob-Hanika-fit downstream.
/// </summary>
public static class HdrEnvironmentImage
{
    /// <summary>Loads the EXR at <paramref name="absolutePath"/>, box-downsamples it in
    /// linear light to <paramref name="targetWidth"/> x <paramref name="targetHeight"/>,
    /// then converts each texel to CIE XYZ (standard sRGB/Rec.709 D65 forward matrix) and
    /// resolves it to an 8-bit sRGB display color via the same
    /// <see cref="SpectralResolve.Resolve"/> chain every other tone-mapped bake in this
    /// codebase uses.</summary>
    public static LdrImage LoadAndToneMap(
        string absolutePath,
        int targetWidth,
        int targetHeight,
        double exposure,
        ToneMapOperator toneMapper
    )
    {
        ArgumentNullException.ThrowIfNull(absolutePath);
        if (targetWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetWidth));
        if (targetHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetHeight));

        var result = Exr.LoadEXR(absolutePath, out var sourceRgba, out var width, out var height);
        if (result != ResultCode.Success)
            throw new InvalidOperationException($"Failed to load EXR '{absolutePath}': {result}.");

        var downsampled = BoxDownsample(sourceRgba, width, height, targetWidth, targetHeight);

        var rgba = new byte[targetWidth * targetHeight * 4];
        for (var texel = 0; texel < targetWidth * targetHeight; texel++)
        {
            var r = downsampled[texel * 3 + 0];
            var g = downsampled[texel * 3 + 1];
            var b = downsampled[texel * 3 + 2];

            var xyz = XyzFromLinearSrgb(r, g, b);
            var srgb = SpectralResolve.Resolve(xyz, exposure, toneMapper);

            rgba[texel * 4 + 0] = ToByte(srgb.X);
            rgba[texel * 4 + 1] = ToByte(srgb.Y);
            rgba[texel * 4 + 2] = ToByte(srgb.Z);
            rgba[texel * 4 + 3] = 255;
        }

        return new LdrImage(targetWidth, targetHeight, rgba);
    }

    /// <summary>Forward sRGB/Rec.709 D65 primaries matrix (linear RGB -> CIE XYZ) -- the
    /// mathematical inverse of <see cref="SpectralResolve.LinearSrgbFromXyz"/>'s matrix,
    /// which only goes the other way (XYZ -> RGB, for display). <paramref name="y"/> is a
    /// radiometric CIE XYZ value, not yet a display color -- exactly the input
    /// <see cref="SpectralResolve.Resolve"/> expects.</summary>
    private static CieXyz XyzFromLinearSrgb(float r, float g, float b) =>
        new(
            0.4124564 * r + 0.3575761 * g + 0.1804375 * b,
            0.2126729 * r + 0.7151522 * g + 0.0721750 * b,
            0.0193339 * r + 0.1191920 * g + 0.9503041 * b
        );

    /// <summary>Averages every source texel of <paramref name="sourceRgba"/> (interleaved
    /// RGBA float, row-major top-to-bottom -- tinyexr's high-level <c>LoadEXR</c> always
    /// normalizes scanline order and expands to 4 channels, alpha defaulted to 1 for
    /// RGB-only sources) whose block maps to each <paramref name="targetWidth"/> x
    /// <paramref name="targetHeight"/> output texel, discarding alpha. Each block is
    /// clamped to at least one source texel so a target dimension larger than the source
    /// still produces a valid (nearest-neighbor-equivalent) result.</summary>
    private static float[] BoxDownsample(
        float[] sourceRgba,
        int sourceWidth,
        int sourceHeight,
        int targetWidth,
        int targetHeight
    )
    {
        var result = new float[targetWidth * targetHeight * 3];

        for (var ty = 0; ty < targetHeight; ty++)
        {
            var y0 = ty * sourceHeight / targetHeight;
            var y1 = Math.Max(y0 + 1, (ty + 1) * sourceHeight / targetHeight);

            for (var tx = 0; tx < targetWidth; tx++)
            {
                var x0 = tx * sourceWidth / targetWidth;
                var x1 = Math.Max(x0 + 1, (tx + 1) * sourceWidth / targetWidth);

                double r = 0.0;
                double g = 0.0;
                double b = 0.0;
                var count = 0;

                for (var sy = y0; sy < y1; sy++)
                {
                    for (var sx = x0; sx < x1; sx++)
                    {
                        var srcTexel = (sy * sourceWidth + sx) * 4;
                        r += sourceRgba[srcTexel + 0];
                        g += sourceRgba[srcTexel + 1];
                        b += sourceRgba[srcTexel + 2];
                        count++;
                    }
                }

                var dstTexel = (ty * targetWidth + tx) * 3;
                result[dstTexel + 0] = (float)(r / count);
                result[dstTexel + 1] = (float)(g / count);
                result[dstTexel + 2] = (float)(b / count);
            }
        }

        return result;
    }

    private static byte ToByte(float channel01) =>
        (byte)Math.Clamp(MathF.Round(channel01 * 255f), 0f, 255f);
}
