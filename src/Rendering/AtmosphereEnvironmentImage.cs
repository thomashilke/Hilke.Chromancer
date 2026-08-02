using System;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Bakes a <see cref="ClearSkyAtmosphere"/> into an in-memory equirectangular
/// <see cref="HdrImage"/> usable as an <see cref="EnvironmentLight"/> source (via
/// <see cref="EnvironmentMapAssetImporter.BuildFromImage(Assets.HdrImage)"/>) -- so
/// <c>Scene.Environment?.AmbientLight</c>'s diffuse/specular IBL (the ambient tint every
/// Lambertian/metallic-roughness surface picks up: sky-blue from above, ground-brown from
/// below) reflects the actual procedural sky instead of an unrelated photograph.
///
/// The per-band radiance itself comes from <paramref name="baker"/>
/// (<see cref="AtmosphereGpuBaker"/>'s GPU compute dispatch, see its doc comment for why --
/// the CPU <see cref="ClearSkyAtmosphere.SkyRadiance"/> path this used to call per-pixel
/// takes hundreds of milliseconds for a grid this size, on top of the multi-second
/// multiple-scattering table it would force eagerly), read back once into a flat float
/// array; only the CIE XYZ -&gt; linear-sRGB conversion below stays CPU-side (cheap). No
/// tone mapping, exposure, or byte quantization happens here -- the sky is genuinely high
/// dynamic range (a near-sun glow can be orders of magnitude brighter than the deep zenith
/// blue), and <see cref="DirectionalLight.Illuminant"/> is likewise a raw, un-exposed
/// physical spectrum; keeping this bake in the same un-exposed physical units lets
/// <see cref="EnvironmentMapAssetImporter.BuildFromImage(Assets.HdrImage)"/>'s
/// <see cref="Spectral.RgbSpectralUpsampling.FitIlluminant"/>-based fit (see
/// <see cref="EnvironmentTextures"/>'s doc comment) preserve that range all the way to the
/// shader instead of crushing it into an 8-bit tone-mapped image first.
///
/// Deliberately excludes the sun disk (unlike <see cref="AtmosphereSkyTexture"/>'s background
/// bake): this feeds only the ambient/indirect term, and <c>Scene.Lights[0]</c>'s direct
/// <see cref="DirectionalLight"/> already supplies the sun's own direct contribution to every
/// material's BRDF -- baking the disk in here too would double-count it. This falls out
/// naturally: <see cref="AtmosphereGpuBaker.BakeSkyRadiance"/> (like the
/// <see cref="ClearSkyAtmosphere.SkyRadiance"/> physics it reimplements) only ever produces
/// scattered skylight (plus the Lambertian ground bounce when a ray hits the ground), never
/// the unscattered solar disk.
/// </summary>
public static class AtmosphereEnvironmentImage
{
    private const int Width = 64;
    private const int Height = 32;

    public static HdrImage Bake(
        GL gl,
        AtmosphereGpuBaker baker,
        SpectralRange range,
        Vector3 sunDirectionWorld,
        double observerHeightM,
        ColorMatchingFunctions cmf
    )
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(baker);

        var bandCount = range.SampleCount;
        var solar = ClearSkyAtmosphere.SolarIrradiance(range);

        using var radianceTexture = new GLTexture(gl, TextureTarget.Texture2DArray);
        unsafe
        {
            radianceTexture.SetImage2DArray(
                Width,
                Height,
                bandCount,
                InternalFormat.R32f,
                PixelFormat.Red,
                PixelType.Float,
                null
            );
        }
        baker.BakeSkyRadiance(
            radianceTexture,
            Width,
            Height,
            sunDirectionWorld,
            observerHeightM,
            solar
        );

        // Layer-major, matching GLTexture.SetImage2DArray's doc comment: all of band 0's
        // Width*Height texels, then band 1's, etc.
        var radiancePixels = radianceTexture.ReadPixelsR32F(bandCount);
        var rgb = new float[Width * Height * 3];
        var bandSamples = new double[bandCount];

        for (var row = 0; row < Height; row++)
        {
            for (var col = 0; col < Width; col++)
            {
                for (var band = 0; band < bandCount; band++)
                    bandSamples[band] = radiancePixels[band * Width * Height + row * Width + col];

                var radiance = new Radiance(new SpectralDistribution(range, bandSamples));
                var xyz = radiance.ToCieXyz(cmf);
                var linear = SpectralResolve.LinearSrgbFromXyz(xyz);

                var texel = row * Width + col;
                rgb[texel * 3 + 0] = linear.X;
                rgb[texel * 3 + 1] = linear.Y;
                rgb[texel * 3 + 2] = linear.Z;
            }
        }

        return new HdrImage(Width, Height, rgb);
    }
}
