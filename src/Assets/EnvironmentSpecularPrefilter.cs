using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// GL-free CPU-side GGX-importance-sampled specular prefilter of an equirectangular
/// environment map (<see cref="LdrImage"/> or <see cref="HdrImage"/>) at one discrete
/// roughness level — the per-level half of a split-sum prefilter (Karis, "Real Shading in
/// Unreal Engine 4", SIGGRAPH 2013), isotropic view=normal=reflection approximation. Reuses
/// the same GGX NDF shape <c>assets/shaders/metallic_roughness.glsl</c>'s <c>ggxD</c>
/// evaluates (<c>alpha = max(roughness^2, 1e-4)</c>, mirroring
/// <see cref="Hilke.Chromancer.Rendering.MetallicRoughnessMaterial"/>'s remap) so the blur
/// this produces matches what direct-light specular in that shader looks like. Uses a
/// deterministic Hammersley low-discrepancy sequence (no RNG state, exactly reproducible)
/// and Duff et al.'s branchless orthonormal-basis construction ("Building an Orthonormal
/// Basis, Revisited", JCGT 2017 — stable at both poles).
/// </summary>
public static class EnvironmentSpecularPrefilter
{
    public static SpectralTextureData Prefilter(
        LdrImage source,
        int width,
        int height,
        double roughness,
        int sampleCount,
        SpectralRange range
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateArguments(width, height, sampleCount);

        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var coefficients = new float[width * height * 3];

        PrefilterCore(
            width,
            height,
            roughness,
            sampleCount,
            (u, v) => SampleBilinear(source, u, v),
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

    /// <summary>HDR counterpart of the <see cref="LdrImage"/> overload above: samples an
    /// already-linear, unbounded <paramref name="source"/> (no sRGB decode needed) and fits
    /// each GGX-weighted average through <see cref="RgbSpectralUpsampling.FitIlluminant"/>
    /// instead of <see cref="RgbSpectralUpsampling.Fit"/>, so a genuinely HDR source's
    /// specular highlight (which can exceed 1, e.g. a sky's near-sun glow) survives into the
    /// returned <see cref="SpectralTextureData.Scales"/> instead of clipping.</summary>
    public static SpectralTextureData Prefilter(
        HdrImage source,
        int width,
        int height,
        double roughness,
        int sampleCount,
        SpectralRange range
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateArguments(width, height, sampleCount);

        var cmf = CieObserver.Resample(range);
        var illuminant = StandardIlluminants.D65(range);
        var coefficients = new float[width * height * 3];
        var scales = new float[width * height];

        PrefilterCore(
            width,
            height,
            roughness,
            sampleCount,
            (u, v) => SampleBilinear(source, u, v),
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

    private static void ValidateArguments(int width, int height, int sampleCount)
    {
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));
        if (sampleCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleCount));
    }

    /// <summary>Shared GGX-importance-sampled prefilter loop: for every destination texel,
    /// draws <paramref name="sampleCount"/> half-vectors around that texel's normal, samples
    /// <paramref name="sampleBilinear"/> (linear light, either decoded sRGB or already-HDR)
    /// at each reflected light direction, and invokes <paramref name="fitDestination"/> with
    /// the resulting nDotL-weighted average -- the only difference between the
    /// <see cref="LdrImage"/> and <see cref="HdrImage"/> overloads is how that average is
    /// then turned into a <see cref="SigmoidPolynomial"/>.</summary>
    private static void PrefilterCore(
        int width,
        int height,
        double roughness,
        int sampleCount,
        Func<double, double, (double R, double G, double B)> sampleBilinear,
        Action<int, double, double, double> fitDestination
    )
    {
        var alpha = Math.Max(roughness * roughness, 1e-4);

        for (var dy = 0; dy < height; dy++)
        {
            for (var dx = 0; dx < width; dx++)
            {
                var n = EquirectangularMapping.UvToDirection(
                    (dx + 0.5) / width,
                    (dy + 0.5) / height
                );
                var (tangent, bitangent) = OrthonormalBasis(n);

                double sumR = 0.0,
                    sumG = 0.0,
                    sumB = 0.0,
                    sumWeight = 0.0;
                for (var i = 0; i < sampleCount; i++)
                {
                    var (u1, u2) = Hammersley(i, sampleCount);

                    // GGX importance sampling of the half-vector (Karis 2013), matching
                    // assets/shaders/metallic_roughness.glsl's ggxD Trowbridge-Reitz NDF.
                    var phi = 2.0 * Math.PI * u1;
                    var cosThetaH = Math.Sqrt((1.0 - u2) / (1.0 + (alpha * alpha - 1.0) * u2));
                    var sinThetaH = Math.Sqrt(Math.Max(0.0, 1.0 - cosThetaH * cosThetaH));

                    var hLocal = new Vector3(
                        (float)(sinThetaH * Math.Cos(phi)),
                        (float)(sinThetaH * Math.Sin(phi)),
                        (float)cosThetaH
                    );
                    var h = tangent * hLocal.X + bitangent * hLocal.Y + n * hLocal.Z;

                    // Reflect the view direction (assumed == n, the standard split-sum
                    // isotropic approximation) about h to get the sampled light direction.
                    var l = 2f * Vector3.Dot(n, h) * h - n;
                    var nDotL = Vector3.Dot(n, l);
                    if (nDotL <= 0f)
                        continue;

                    var (u, v) = EquirectangularMapping.DirectionToUv(l);
                    var (r, g, b) = sampleBilinear(u, v);

                    sumR += r * nDotL;
                    sumG += g * nDotL;
                    sumB += b * nDotL;
                    sumWeight += nDotL;
                }

                double fitR,
                    fitG,
                    fitB;
                if (sumWeight > 0.0)
                {
                    fitR = sumR / sumWeight;
                    fitG = sumG / sumWeight;
                    fitB = sumB / sumWeight;
                }
                else
                {
                    // No sample landed in the upper hemisphere (possible at grazing
                    // directions with a small sample count) -- fall back to the source's own
                    // unfiltered texel at n rather than black.
                    var (nu, nv) = EquirectangularMapping.DirectionToUv(n);
                    (fitR, fitG, fitB) = sampleBilinear(nu, nv);
                }

                fitDestination(dy * width + dx, fitR, fitG, fitB);
            }
        }
    }

    private static (Vector3 Tangent, Vector3 Bitangent) OrthonormalBasis(Vector3 n)
    {
        var sign = MathF.CopySign(1f, n.Z);
        var a = -1f / (sign + n.Z);
        var b = n.X * n.Y * a;
        var tangent = new Vector3(1f + sign * n.X * n.X * a, sign * b, -sign * n.X);
        var bitangent = new Vector3(b, sign + n.Y * n.Y * a, -n.Y);
        return (tangent, bitangent);
    }

    // Hammersley low-discrepancy 2D sequence: (i/N, VanDerCorput(i)) via bit-reversal.
    private static (double U1, double U2) Hammersley(int i, int sampleCount)
    {
        var bits = (uint)i;
        bits = (bits << 16) | (bits >> 16);
        bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
        bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
        bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
        bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
        var vanDerCorput = bits * 2.3283064365386963e-10; // bits / 2^32
        return ((double)i / sampleCount, vanDerCorput);
    }

    private static (double R, double G, double B) SampleBilinear(LdrImage image, double u, double v)
    {
        // Repeat on U (longitude wraps), clamp on V (latitude does not) -- matches the GL
        // sampler state EnvironmentMapAssetImporter configures for the uploaded texture.
        var x = u * image.Width - 0.5;
        var y = Math.Clamp(v * image.Height - 0.5, 0.0, image.Height - 1.0);

        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var fx = x - x0;
        var fy = y - y0;

        var x1 = Wrap(x0 + 1, image.Width);
        var y1 = Math.Clamp(y0 + 1, 0, image.Height - 1);
        x0 = Wrap(x0, image.Width);
        y0 = Math.Clamp(y0, 0, image.Height - 1);

        var (r00, g00, b00) = LinearTexel(image, x0, y0);
        var (r10, g10, b10) = LinearTexel(image, x1, y0);
        var (r01, g01, b01) = LinearTexel(image, x0, y1);
        var (r11, g11, b11) = LinearTexel(image, x1, y1);

        return BilinearLerp(r00, r10, r01, r11, g00, g10, g01, g11, b00, b10, b01, b11, fx, fy);
    }

    private static (double R, double G, double B) SampleBilinear(HdrImage image, double u, double v)
    {
        var x = u * image.Width - 0.5;
        var y = Math.Clamp(v * image.Height - 0.5, 0.0, image.Height - 1.0);

        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        var fx = x - x0;
        var fy = y - y0;

        var x1 = Wrap(x0 + 1, image.Width);
        var y1 = Math.Clamp(y0 + 1, 0, image.Height - 1);
        x0 = Wrap(x0, image.Width);
        y0 = Math.Clamp(y0, 0, image.Height - 1);

        var (r00, g00, b00) = LinearTexel(image, x0, y0);
        var (r10, g10, b10) = LinearTexel(image, x1, y0);
        var (r01, g01, b01) = LinearTexel(image, x0, y1);
        var (r11, g11, b11) = LinearTexel(image, x1, y1);

        return BilinearLerp(r00, r10, r01, r11, g00, g10, g01, g11, b00, b10, b01, b11, fx, fy);
    }

    private static (double R, double G, double B) BilinearLerp(
        double r00,
        double r10,
        double r01,
        double r11,
        double g00,
        double g10,
        double g01,
        double g11,
        double b00,
        double b10,
        double b01,
        double b11,
        double fx,
        double fy
    )
    {
        double Lerp(double a, double b, double t) => a + (b - a) * t;
        return (
            Lerp(Lerp(r00, r10, fx), Lerp(r01, r11, fx), fy),
            Lerp(Lerp(g00, g10, fx), Lerp(g01, g11, fx), fy),
            Lerp(Lerp(b00, b10, fx), Lerp(b01, b11, fx), fy)
        );
    }

    private static int Wrap(int x, int size) => ((x % size) + size) % size;

    private static (double R, double G, double B) LinearTexel(LdrImage image, int x, int y)
    {
        var texel = y * image.Width + x;
        return (
            RgbSpectralUpsampling.SrgbToLinear(image.Rgba[texel * 4 + 0] / 255.0),
            RgbSpectralUpsampling.SrgbToLinear(image.Rgba[texel * 4 + 1] / 255.0),
            RgbSpectralUpsampling.SrgbToLinear(image.Rgba[texel * 4 + 2] / 255.0)
        );
    }

    private static (double R, double G, double B) LinearTexel(HdrImage image, int x, int y)
    {
        var texel = y * image.Width + x;
        return (image.Rgb[texel * 3 + 0], image.Rgb[texel * 3 + 1], image.Rgb[texel * 3 + 2]);
    }
}
