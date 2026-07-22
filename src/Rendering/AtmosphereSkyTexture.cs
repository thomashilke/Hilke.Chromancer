using System;
using System.Numerics;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Bakes a <see cref="ClearSkyAtmosphere"/> into a 128x64 equirectangular, 32-band spectral
/// GL texture array (one <see cref="GLTexture"/>, <c>Texture2DArray</c>, one layer per
/// spectral band) -- the background <c>atmosphere.glsl</c> samples directly, with no RGB or
/// Jakob-Hanika sigmoid round-trip (unlike <see cref="EnvironmentLight"/>'s coefficient
/// textures): each layer already holds genuine per-band radiance in W.sr^-1.m^-2.nm^-1.
///
/// GL-bound (owns a real <see cref="GLTexture"/>) -- no automated test exists for this type
/// itself; verify by running the app (see <c>AGENTS.md</c>'s Testing &amp; QA section). Its
/// pure-math direction-to-view-parameters helper (<see cref="ComputeViewParameters"/>) is
/// GL-free and unit tested directly (see <c>AtmosphereSkyTextureTests</c>).
/// </summary>
public sealed class AtmosphereSkyTexture : IDisposable
{
    public const int Width = 128;
    public const int Height = 64;

    public GLTexture Texture { get; }

    public AtmosphereSkyTexture(
        GL gl,
        ClearSkyAtmosphere atmosphere,
        Vector3 sunDirectionWorld,
        double observerHeightM
    )
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(atmosphere);

        Texture = new GLTexture(gl, TextureTarget.Texture2DArray);

        var bandCount = atmosphere.Range.SampleCount;
        var pixels = new float[bandCount * Width * Height];
        var solar = ClearSkyAtmosphere.SolarIrradiance(atmosphere.Range);

        for (var row = 0; row < Height; row++)
        {
            for (var col = 0; col < Width; col++)
            {
                var u = (col + 0.5) / Width;
                var v = (row + 0.5) / Height;
                var direction = EquirectangularMapping.UvToDirection(u, v);
                var radiance = SampleSkyRadiance(
                    atmosphere,
                    direction,
                    sunDirectionWorld,
                    observerHeightM,
                    solar
                );
                for (var band = 0; band < bandCount; band++)
                    pixels[band * Width * Height + row * Width + col] = (float)radiance.Value[band];
            }
        }

        unsafe
        {
            fixed (float* p = pixels)
            {
                Texture.SetImage2DArray(
                    Width,
                    Height,
                    bandCount,
                    InternalFormat.R32f,
                    PixelFormat.Red,
                    PixelType.Float,
                    p
                );
            }
        }

        // Same equirectangular sampler convention as EnvironmentMapAssetImporter.ConfigureSampler:
        // longitude wraps (Repeat on S), latitude does not (ClampToEdge on T).
        Texture.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.Repeat);
        Texture.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
        Texture.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        Texture.SetParameter(TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
    }

    /// <summary>Pure math, GL-free: converts a world-space view <paramref name="direction"/>
    /// and the world-space <paramref name="sunDirection"/> (both need not be normalized) into
    /// the (viewCosZenith, sunRelativeAzimuthCos) pair <see cref="ClearSkyAtmosphere.SkyRadiance"/>
    /// expects. World is Y-up (matches <see cref="EquirectangularMapping"/>/<see cref="Camera.ViewMatrix"/>):
    /// <c>viewCosZenith = dot(direction, up)</c>; <c>sunRelativeAzimuthCos</c> is the cosine
    /// of the angle between <paramref name="direction"/>'s and <paramref name="sunDirection"/>'s
    /// projections onto the horizontal (up-orthogonal) plane, defaulting to 1.0 when either
    /// projection is degenerate (a direction or sun pointing straight up/down -- azimuth is
    /// undefined there, not <c>NaN</c>).</summary>
    public static (double ViewCosZenith, double SunRelativeAzimuthCos) ComputeViewParameters(
        Vector3 direction,
        Vector3 sunDirection
    )
    {
        var d = Vector3.Normalize(direction);
        var s = Vector3.Normalize(sunDirection);
        var up = Vector3.UnitY;

        var viewCosZenith = Vector3.Dot(d, up);
        var dirHoriz = d - up * viewCosZenith;
        var sunHoriz = s - up * Vector3.Dot(s, up);
        var dirLen = dirHoriz.Length();
        var sunLen = sunHoriz.Length();
        if (dirLen < 1e-6f || sunLen < 1e-6f)
            return (viewCosZenith, 1.0);

        var cosAz = Vector3.Dot(dirHoriz / dirLen, sunHoriz / sunLen);
        return (viewCosZenith, Math.Clamp((double)cosAz, -1.0, 1.0));
    }

    /// <summary>Shared by every atmosphere baker (this type's background sky texture,
    /// <see cref="AtmosphereEnvironmentImage"/>'s ambient IBL source): resolves
    /// <paramref name="sunDirectionWorld"/>'s zenith cosine once and evaluates
    /// <see cref="ClearSkyAtmosphere.SkyRadiance"/> for one world-space view
    /// <paramref name="direction"/>.</summary>
    public static Radiance SampleSkyRadiance(
        ClearSkyAtmosphere atmosphere,
        Vector3 direction,
        Vector3 sunDirectionWorld,
        double observerHeightM,
        SpectralDistribution extraterrestrialSolarIrradiance
    )
    {
        var sun = Vector3.Normalize(sunDirectionWorld);
        var sunCosZenith = (double)Vector3.Dot(sun, Vector3.UnitY);
        var (viewCosZenith, sunRelativeAzimuthCos) = ComputeViewParameters(direction, sun);
        return atmosphere.SkyRadiance(
            observerHeightM,
            viewCosZenith,
            sunRelativeAzimuthCos,
            sunCosZenith,
            extraterrestrialSolarIrradiance
        );
    }

    public void Dispose() => Texture.Dispose();
}
