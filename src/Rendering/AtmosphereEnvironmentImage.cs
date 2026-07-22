using System;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Bakes a <see cref="ClearSkyAtmosphere"/> into an in-memory equirectangular
/// <see cref="LdrImage"/> usable as an <see cref="EnvironmentLight"/> source (via
/// <see cref="EnvironmentMapAssetImporter.BuildFromImage"/>) -- so <see cref="Scene.Environment"/>'s
/// diffuse/specular IBL (the ambient tint every Lambertian/metallic-roughness surface picks
/// up: sky-blue from above, ground-brown from below) reflects the actual procedural sky
/// instead of an unrelated photograph. Same input <see cref="EnvironmentMapAssetImporter.BuildFromImage"/>
/// already knows how to turn into <see cref="EnvironmentTextures"/> -- no change needed to
/// <see cref="Assets.SpectralImageSource"/>/<see cref="Assets.EnvironmentSpecularPrefilter"/>/
/// <see cref="Assets.EnvironmentIrradianceMap"/>, all of which already operate on
/// <see cref="LdrImage"/>.
///
/// The per-band radiance itself comes from <paramref name="baker"/>
/// (<see cref="AtmosphereGpuBaker"/>'s GPU compute dispatch, see its doc comment for why --
/// the CPU <see cref="ClearSkyAtmosphere.SkyRadiance"/> path this used to call per-pixel
/// takes hundreds of milliseconds for a grid this size, on top of the multi-second
/// multiple-scattering table it would force eagerly), read back once into a flat float
/// array; only the CIE XYZ + tone-map + LDR-byte packing below stays CPU-side (cheap,
/// and shared with every other tone-mapped bake in this codebase, e.g.
/// <see cref="SpectralResolve.Resolve"/>).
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

    public static LdrImage Bake(
        GL gl,
        AtmosphereGpuBaker baker,
        SpectralRange range,
        Vector3 sunDirectionWorld,
        double observerHeightM,
        ColorMatchingFunctions cmf,
        double exposure,
        ToneMapOperator toneMapper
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
        var rgba = new byte[Width * Height * 4];
        var bandSamples = new double[bandCount];

        for (var row = 0; row < Height; row++)
        {
            for (var col = 0; col < Width; col++)
            {
                for (var band = 0; band < bandCount; band++)
                    bandSamples[band] = radiancePixels[band * Width * Height + row * Width + col];

                var radiance = new Radiance(new SpectralDistribution(range, bandSamples));
                var xyz = radiance.ToCieXyz(cmf);
                var srgb = SpectralResolve.Resolve(xyz, exposure, toneMapper);

                var texel = row * Width + col;
                rgba[texel * 4 + 0] = ToByte(srgb.X);
                rgba[texel * 4 + 1] = ToByte(srgb.Y);
                rgba[texel * 4 + 2] = ToByte(srgb.Z);
                rgba[texel * 4 + 3] = 255;
            }
        }

        return new LdrImage(Width, Height, rgba);
    }

    private static byte ToByte(float channel01) =>
        (byte)Math.Clamp(MathF.Round(channel01 * 255f), 0f, 255f);
}
