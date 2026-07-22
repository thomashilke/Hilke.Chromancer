using System;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Bakes a <see cref="ClearSkyAtmosphere"/> into an in-memory equirectangular
/// <see cref="LdrImage"/> usable as an <see cref="EnvironmentLight"/> source (via
/// <see cref="EnvironmentMapAssetImporter.BuildFromImage"/>) -- so <see cref="Scene.Environment"/>'s
/// diffuse/specular IBL (the ambient tint every Lambertian/metallic-roughness surface picks
/// up: sky-blue from above, ground-brown from below) reflects the actual procedural sky
/// instead of an unrelated photograph. GL-free: produces only an <see cref="LdrImage"/>, the
/// same input <see cref="EnvironmentMapAssetImporter.BuildFromImage"/> already knows how to
/// turn into <see cref="EnvironmentTextures"/> -- no change needed to
/// <see cref="Assets.SpectralImageSource"/>/<see cref="Assets.EnvironmentSpecularPrefilter"/>/
/// <see cref="Assets.EnvironmentIrradianceMap"/>, all of which already operate on
/// <see cref="LdrImage"/>.
///
/// Deliberately excludes the sun disk (unlike <see cref="AtmosphereSkyTexture"/>'s background
/// bake): this feeds only the ambient/indirect term, and <c>Scene.Lights[0]</c>'s direct
/// <see cref="DirectionalLight"/> already supplies the sun's own direct contribution to every
/// material's BRDF -- baking the disk in here too would double-count it. This falls out
/// naturally: <see cref="ClearSkyAtmosphere.SkyRadiance"/> only ever returns scattered
/// skylight (plus the Lambertian ground bounce when a ray hits the ground), never the
/// unscattered solar disk.
/// </summary>
public static class AtmosphereEnvironmentImage
{
    private const int Width = 64;
    private const int Height = 32;

    public static LdrImage Bake(
        ClearSkyAtmosphere atmosphere,
        Vector3 sunDirectionWorld,
        double observerHeightM,
        ColorMatchingFunctions cmf,
        double exposure,
        ToneMapOperator toneMapper
    )
    {
        ArgumentNullException.ThrowIfNull(atmosphere);

        var solar = ClearSkyAtmosphere.SolarIrradiance(atmosphere.Range);
        var rgba = new byte[Width * Height * 4];

        for (var row = 0; row < Height; row++)
        {
            for (var col = 0; col < Width; col++)
            {
                var u = (col + 0.5) / Width;
                var v = (row + 0.5) / Height;
                var direction = EquirectangularMapping.UvToDirection(u, v);
                var radiance = AtmosphereSkyTexture.SampleSkyRadiance(
                    atmosphere,
                    direction,
                    sunDirectionWorld,
                    observerHeightM,
                    solar
                );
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
