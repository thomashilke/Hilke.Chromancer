using System;
using System.IO;
using System.Numerics;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// GPU compute-shader reimplementation of <see cref="Spectral.ClearSkyAtmosphere"/>'s ray
/// march (<c>assets/shaders/atmosphere_transmittance.comp.glsl</c>,
/// <c>atmosphere_multiscatter.comp.glsl</c>, <c>atmosphere_sky_radiance.comp.glsl</c> --
/// hand-ported GLSL mirroring <see cref="Spectral.AtmosphereMedium"/>/
/// <see cref="Spectral.AtmosphereRayMarch"/>/<see cref="Spectral.TransmittanceLut"/>/
/// <see cref="Spectral.MultipleScatteringLut"/> exactly, same "no #include, duplicate by
/// hand" convention <c>Assets.EquirectangularMapping</c>'s doc comment describes). The CPU
/// model's single-threaded ray march takes several seconds to bake a whole sky texture
/// (~5s for the multiple-scattering table alone, ~2s for a 128x64 background bake, at the
/// renderer's default 32-band range) because every ray-march sample allocates a fresh
/// <see cref="Spectral.SpectralDistribution"/> array; this baker runs the identical physics
/// as three compute dispatches instead, one thread per grid cell/pixel, finishing in
/// milliseconds. Float32 throughout (real-time atmosphere shaders — Bruneton's, Hillaire's —
/// use float32 too), unlike the CPU model's double precision; the CPU model remains the
/// tested physical reference (<c>Spectral.Tests</c>) and backs the app's one remaining cheap
/// CPU call, <see cref="Spectral.ClearSkyAtmosphere.DirectSunIrradiance"/>.
///
/// Construction builds the transmittance and multiple-scattering lookup tables once, as two
/// owned intermediate <see cref="GLTexture"/>s (never exposed — nothing outside this baker
/// needs them). <see cref="BakeSkyRadiance"/> can then run any number of times against those
/// same tables — e.g. once for <see cref="AtmosphereSkyTexture"/>'s 128x64 background and
/// once for <see cref="AtmosphereEnvironmentImage"/>'s 64x32 ambient IBL source.
/// </summary>
public sealed class AtmosphereGpuBaker : IDisposable
{
    private const int TransmittanceWidth = 64; // cos-zenith axis -- must match the .comp.glsl files' #defines
    private const int TransmittanceHeight = 64; // height axis
    private const int MultiScatterWidth = 32; // sun-cos-zenith axis
    private const int MultiScatterHeight = 32; // height axis
    private const uint LocalSize = 8; // must match every .comp.glsl's local_size_x/y

    private readonly GL _gl;
    private readonly int _bandCount;
    private readonly SpectralDistribution _rayleighCoefficient;
    private readonly SpectralDistribution _ozoneAbsorptionAtPeak;
    private readonly SpectralDistribution _groundAlbedo;
    private readonly GLShaderProgram _transmittanceProgram;
    private readonly GLShaderProgram _multiScatterProgram;
    private readonly GLShaderProgram _skyRadianceProgram;
    private readonly GLTexture _transmittanceLut;
    private readonly GLTexture _multiScatterLut;
    private bool _disposed;

    /// <summary>Builds both lookup tables immediately for an atmosphere sharing
    /// <paramref name="atmosphere"/>'s range and ground albedo (its own CPU-side lazy LUTs,
    /// if never separately triggered, are never built -- see
    /// <see cref="Spectral.ClearSkyAtmosphere"/>'s doc comment). <paramref name="shadersDirectory"/>
    /// is the same directory <see cref="IShaderService"/> resolves shader paths against
    /// (e.g. <c>Program.shadersDir</c>); read directly with <see cref="File.ReadAllText"/>
    /// rather than through <see cref="IShaderService"/>, since these compute programs are
    /// compiled once and never hot-reload-tracked.</summary>
    public AtmosphereGpuBaker(GL gl, string shadersDirectory, ClearSkyAtmosphere atmosphere)
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(shadersDirectory);
        ArgumentNullException.ThrowIfNull(atmosphere);

        _gl = gl;
        _bandCount = atmosphere.Range.SampleCount;
        _rayleighCoefficient = AtmosphereMedium.RayleighCoefficient(atmosphere.Range);
        _ozoneAbsorptionAtPeak =
            EarthAtmosphereSpectra.OzoneCrossSection(atmosphere.Range)
            * AtmosphereMedium.OzoneMaxNumberDensityM3;
        _groundAlbedo = atmosphere.GroundAlbedo;

        _transmittanceProgram = GLShaderProgram.CompileCompute(
            gl,
            ReadShaderSource(shadersDirectory, "atmosphere_transmittance.comp.glsl")
        );
        _multiScatterProgram = GLShaderProgram.CompileCompute(
            gl,
            ReadShaderSource(shadersDirectory, "atmosphere_multiscatter.comp.glsl")
        );
        _skyRadianceProgram = GLShaderProgram.CompileCompute(
            gl,
            ReadShaderSource(shadersDirectory, "atmosphere_sky_radiance.comp.glsl")
        );

        _transmittanceLut = BuildLutTexture(TransmittanceWidth, TransmittanceHeight);
        _multiScatterLut = BuildLutTexture(MultiScatterWidth, MultiScatterHeight);

        BakeTransmittanceLut();
        BakeMultiScatterLut();
    }

    private static string ReadShaderSource(string shadersDirectory, string relativePath) =>
        File.ReadAllText(Path.Combine(shadersDirectory, relativePath));

    /// <summary>Allocates an unfilled <paramref name="width"/> x <paramref name="height"/>
    /// x band-count R32F <c>Texture2DArray</c>, bilinearly filtered with clamped edges --
    /// the same sampler convention the compute shaders' <c>sampleTransmittanceLut</c>/
    /// <c>sampleMultiScatterLut</c> helpers assume (see their doc comments).</summary>
    private GLTexture BuildLutTexture(int width, int height)
    {
        var texture = new GLTexture(_gl, TextureTarget.Texture2DArray);
        unsafe
        {
            texture.SetImage2DArray(
                width,
                height,
                _bandCount,
                InternalFormat.R32f,
                PixelFormat.Red,
                PixelType.Float,
                null
            );
        }
        texture.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        texture.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
        texture.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        texture.SetParameter(TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
        return texture;
    }

    private void BakeTransmittanceLut()
    {
        _transmittanceProgram.Use();
        _transmittanceProgram.SetUniform("uRayleighCoefficient", _rayleighCoefficient);
        _transmittanceProgram.SetUniform("uOzoneAbsorptionAtPeak", _ozoneAbsorptionAtPeak);
        _transmittanceLut.BindImage(0, GLEnum.WriteOnly, GLEnum.R32f);
        Dispatch(_transmittanceProgram, TransmittanceWidth, TransmittanceHeight);
    }

    private void BakeMultiScatterLut()
    {
        _multiScatterProgram.Use();
        _multiScatterProgram.SetUniform("uRayleighCoefficient", _rayleighCoefficient);
        _multiScatterProgram.SetUniform("uOzoneAbsorptionAtPeak", _ozoneAbsorptionAtPeak);
        _multiScatterProgram.SetUniform("uGroundAlbedo", _groundAlbedo);
        _transmittanceLut.Bind(TextureUnit.Texture0);
        _multiScatterProgram.SetUniform("uTransmittanceLut", 0);
        _multiScatterLut.BindImage(0, GLEnum.WriteOnly, GLEnum.R32f);
        Dispatch(_multiScatterProgram, MultiScatterWidth, MultiScatterHeight);
    }

    /// <summary>Bakes per-band sky radiance (see
    /// <see cref="Spectral.ClearSkyAtmosphere.SkyRadiance"/> -- single + multiple
    /// scattering, planet self-shadowing, the Lambertian ground bounce, never the sun disk
    /// itself) into every texel of <paramref name="output"/>, an already-allocated
    /// <paramref name="width"/> x <paramref name="height"/> x band-count R32F
    /// <c>Texture2DArray</c> equirectangular grid (see
    /// <c>Assets.EquirectangularMapping</c>). Callable any number of times against the same
    /// baked lookup tables, e.g. once per <see cref="AtmosphereSkyTexture"/>/
    /// <see cref="AtmosphereEnvironmentImage"/> bake.</summary>
    public void BakeSkyRadiance(
        GLTexture output,
        int width,
        int height,
        Vector3 sunDirectionWorld,
        double observerHeightM,
        SpectralDistribution solarIrradiance
    )
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(output);

        _skyRadianceProgram.Use();
        _skyRadianceProgram.SetUniform("uRayleighCoefficient", _rayleighCoefficient);
        _skyRadianceProgram.SetUniform("uOzoneAbsorptionAtPeak", _ozoneAbsorptionAtPeak);
        _skyRadianceProgram.SetUniform("uGroundAlbedo", _groundAlbedo);
        _skyRadianceProgram.SetUniform("uSolarIrradiance", solarIrradiance);
        _skyRadianceProgram.SetUniform("uSunDirectionWorld", sunDirectionWorld);
        _skyRadianceProgram.SetUniform("uObserverHeightM", (float)observerHeightM);

        _transmittanceLut.Bind(TextureUnit.Texture0);
        _skyRadianceProgram.SetUniform("uTransmittanceLut", 0);
        _multiScatterLut.Bind(TextureUnit.Texture1);
        _skyRadianceProgram.SetUniform("uMultiScatterLut", 1);
        output.BindImage(0, GLEnum.WriteOnly, GLEnum.R32f);

        Dispatch(_skyRadianceProgram, width, height);
    }

    private static void Dispatch(GLShaderProgram program, int width, int height)
    {
        var groupsX = (uint)((width + LocalSize - 1) / LocalSize);
        var groupsY = (uint)((height + LocalSize - 1) / LocalSize);
        program.Dispatch(groupsX, groupsY, 1);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(AtmosphereGpuBaker));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _transmittanceProgram.Dispose();
        _multiScatterProgram.Dispose();
        _skyRadianceProgram.Dispose();
        _transmittanceLut.Dispose();
        _multiScatterLut.Dispose();
        _disposed = true;
    }
}
