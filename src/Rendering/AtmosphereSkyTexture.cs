using System;
using System.Numerics;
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
/// The bake itself runs on <paramref name="baker"/> (<see cref="AtmosphereGpuBaker"/>) as a
/// GPU compute dispatch directly into <see cref="Texture"/> -- see that type's doc comment
/// for why (the CPU <see cref="ClearSkyAtmosphere.SkyRadiance"/> path this used to call
/// per-pixel takes seconds for a grid this size). GL-bound (owns a real
/// <see cref="GLTexture"/>) -- no automated test exists for this type itself; verify by
/// running the app (see <c>AGENTS.md</c>'s Testing &amp; QA section). Its pure-math
/// direction-to-view-parameters helper (<see cref="ComputeViewParameters"/>) and its
/// horizon-biased UV mapping (<see cref="DirectionToUv"/>/<see cref="UvToDirection"/>) are
/// both GL-free and unit tested directly (see <c>AtmosphereSkyTextureTests</c>) -- both are
/// also ported into <c>assets/shaders/atmosphere_sky_radiance.comp.glsl</c>'s <c>main</c>
/// (the inverse, UV -&gt; direction, used for the bake) and <c>atmosphere.glsl</c>'s
/// <c>directionToSkyUv</c> (the forward, direction -&gt; UV, used for the background sample),
/// both of which must stay in lock-step with the pair below.
/// </summary>
public sealed class AtmosphereSkyTexture : IDisposable
{
    public const int Width = 128;
    public const int Height = 64;

    public GLTexture Texture { get; }

    public AtmosphereSkyTexture(
        GL gl,
        AtmosphereGpuBaker baker,
        ClearSkyAtmosphere atmosphere,
        Vector3 sunDirectionWorld,
        double observerHeightM
    )
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(baker);
        ArgumentNullException.ThrowIfNull(atmosphere);

        Texture = new GLTexture(gl, TextureTarget.Texture2DArray);

        var bandCount = atmosphere.Range.SampleCount;

        unsafe
        {
            Texture.SetImage2DArray(
                Width,
                Height,
                bandCount,
                InternalFormat.R32f,
                PixelFormat.Red,
                PixelType.Float,
                null
            );
        }

        // Same equirectangular sampler convention as EnvironmentMapAssetImporter.ConfigureSampler:
        // longitude wraps (Repeat on S), latitude does not (ClampToEdge on T). Set before the
        // compute dispatch writes the texels -- irrelevant to imageStore, but keeps this
        // texture fully configured the moment the bake below completes.
        Texture.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.Repeat);
        Texture.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
        Texture.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        Texture.SetParameter(TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);

        Rebake(baker, atmosphere, sunDirectionWorld, observerHeightM);
    }

    /// <summary>Re-runs the GPU compute dispatch against the same already-allocated
    /// <see cref="Texture"/> for a new <paramref name="sunDirectionWorld"/> (and/or
    /// <paramref name="observerHeightM"/>) -- e.g. <see cref="AtmosphereSunController"/>
    /// calling this every time the sun moves. Cheap: a single compute dispatch against
    /// <paramref name="baker"/>'s already-built lookup tables, no texture reallocation --
    /// safe to call every frame, unlike the ambient IBL's CPU-side
    /// <see cref="EnvironmentMapAssetImporter.BuildFromImage"/> rebuild
    /// (see <see cref="AtmosphereSunController"/>'s doc comment for the cost split).</summary>
    public void Rebake(
        AtmosphereGpuBaker baker,
        ClearSkyAtmosphere atmosphere,
        Vector3 sunDirectionWorld,
        double observerHeightM
    )
    {
        ArgumentNullException.ThrowIfNull(baker);
        ArgumentNullException.ThrowIfNull(atmosphere);

        var solar = ClearSkyAtmosphere.SolarIrradiance(atmosphere.Range);
        baker.BakeSkyRadiance(Texture, Width, Height, sunDirectionWorld, observerHeightM, solar);
    }

    /// <summary>Pure math, GL-free: converts a world-space view <paramref name="direction"/>
    /// and the world-space <paramref name="sunDirection"/> (both need not be normalized) into
    /// the (viewCosZenith, sunRelativeAzimuthCos) pair <see cref="ClearSkyAtmosphere.SkyRadiance"/>
    /// expects. World is Y-up (matches <see cref="Assets.EquirectangularMapping"/>/<see cref="Camera.ViewMatrix"/>):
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

    /// <summary>Pure math, GL-free: this texture's own equirectangular direction-&gt;UV
    /// mapping, distinct from (and NOT interchangeable with) the general-purpose
    /// <see cref="Assets.EquirectangularMapping"/> used by imported/prefiltered environment
    /// maps elsewhere. Longitude (<c>U</c>) is identical to that convention (Y-up,
    /// <c>u=0.5</c> faces <c>-Z</c>), but latitude (<c>V</c>) applies a horizon-biased warp:
    /// <see cref="ClearSkyAtmosphere.SkyRadiance"/>'s ray march has a near-discontinuity
    /// right at the horizon (a view ray either grazes past the planet into open sky or clips
    /// the ground and picks up its Lambertian bounce term), and a *uniform* latitude spacing
    /// at this texture's fixed 64-row resolution puts only ~2.8 degrees between samples
    /// there -- the texture's GL_LINEAR sampling then blends straight across that
    /// discontinuity into a visible artificial band (exactly what it is: a linear
    /// interpolation between two dissimilar texture samples). Concentrating texel density
    /// at the horizon (<c>v = 0.5</c>) and easing off toward the poles (where the sky is
    /// smooth and needs little resolution) via a signed-sqrt remap of the elevation angle
    /// shrinks that band from ~2.8 degrees to ~0.04 degrees between the two texels
    /// straddling the horizon -- imperceptible in practice. <see cref="UvToDirection"/> is
    /// its exact inverse.</summary>
    public static (double U, double V) DirectionToUv(Vector3 direction)
    {
        var d = Vector3.Normalize(direction);
        var u = Math.Atan2(d.X, -d.Z) / (2.0 * Math.PI) + 0.5;
        var y = Math.Clamp((double)d.Y, -1.0, 1.0);
        var elevationRadians = Math.Asin(y); // +pi/2 zenith, -pi/2 nadir, 0 at the horizon
        var t = -elevationRadians / (Math.PI / 2.0); // -1 zenith .. 0 horizon .. +1 nadir
        var a = Math.Sign(t) * Math.Sqrt(Math.Abs(t));
        var v = 0.5 + 0.5 * a;
        return (u, v);
    }

    /// <summary>Exact inverse of <see cref="DirectionToUv"/> -- see its doc comment for the
    /// horizon-biased latitude warp this undoes to recover a world direction.</summary>
    public static Vector3 UvToDirection(double u, double v)
    {
        var phi = (u - 0.5) * 2.0 * Math.PI;
        var a = 2.0 * v - 1.0;
        var t = Math.Sign(a) * a * a;
        var elevationRadians = -t * (Math.PI / 2.0);
        var sinTheta = Math.Cos(elevationRadians); // theta = pi/2 - elevation
        return new Vector3(
            (float)(sinTheta * Math.Sin(phi)),
            (float)Math.Sin(elevationRadians),
            (float)(-sinTheta * Math.Cos(phi))
        );
    }

    public void Dispose() => Texture.Dispose();
}
