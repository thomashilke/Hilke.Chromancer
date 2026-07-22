using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Makes the sun a genuine real-time parameter of Hillaire's clear-sky model instead of a
/// value baked once at startup: couples one live <see cref="SunDirectionWorld"/> to every
/// piece of state it feeds -- the visible sky-dome background
/// (<see cref="AtmosphereSkyTexture"/>), the scene's direct <see cref="DirectionalLight"/>,
/// and the ambient image-based <see cref="EnvironmentLight"/>.
///
/// The three consumers have very different update costs, so <see cref="SetSunDirection"/>
/// splits them into a fast path and a throttled one:
///  - Sky-dome texture: <see cref="AtmosphereSkyTexture.Rebake"/>, one GPU compute dispatch
///    against <see cref="AtmosphereGpuBaker"/>'s already-built transmittance/multiple-
///    scattering LUTs -- sub-millisecond, safe every call.
///  - Direct light: <see cref="ClearSkyAtmosphere.DirectSunIrradiance"/>, a single bilinear
///    transmittance-LUT lookup -- also sub-millisecond, safe every call.
///  - Ambient IBL: <see cref="AtmosphereEnvironmentImage.Bake"/>'s GPU dispatch + CPU
///    readback, then <see cref="EnvironmentMapAssetImporter.BuildFromImage"/>'s CPU-side
///    Jakob-Hanika spectral upsample, GGX-prefiltered mip chain, and diffuse-irradiance
///    convolution -- measured 100-700ms for a 64x32 bake depending on source-image color
///    variety, far too slow to run every frame without stalling the render thread. Marked
///    dirty by <see cref="SetSunDirection"/>; actually rebaked by <see cref="Update"/> at
///    most once per <see cref="AmbientRebakeInterval"/>.
/// </summary>
public sealed class AtmosphereSunController
{
    public static readonly TimeSpan DefaultAmbientRebakeInterval = TimeSpan.FromSeconds(0.5);

    private readonly GL _gl;
    private readonly AtmosphereGpuBaker _baker;
    private readonly ClearSkyAtmosphere _atmosphere;
    private readonly AtmosphereSkyTexture _skyTexture;
    private readonly EnvironmentLight _environmentLight;
    private readonly EnvironmentMapAssetImporter _environmentImporter;
    private readonly DirectionalLight _directionalLight;
    private readonly SpectralRange _range;
    private readonly ColorMatchingFunctions _cmf;
    private readonly double _exposure;
    private readonly ToneMapOperator _toneMapper;
    private readonly double _observerHeightM;
    private readonly TimeSpan _ambientRebakeInterval;

    private bool _ambientDirty;
    private double _secondsSinceAmbientRebake;

    /// <summary>The sun's current world-space direction (normalized, points from the ground
    /// toward the sun -- same convention as <see cref="DirectionalLight.DirectionWorld"/>).</summary>
    public Vector3 SunDirectionWorld { get; private set; }

    /// <param name="initialSunDirectionWorld">Must already match what <paramref name="skyTexture"/>,
    /// <paramref name="directionalLight"/>, and <paramref name="environmentLight"/> were
    /// baked against at construction -- this controller only rebakes on a subsequent
    /// <see cref="SetSunDirection"/> call, it does not redundantly rebake at startup.</param>
    public AtmosphereSunController(
        GL gl,
        AtmosphereGpuBaker baker,
        ClearSkyAtmosphere atmosphere,
        AtmosphereSkyTexture skyTexture,
        EnvironmentLight environmentLight,
        EnvironmentMapAssetImporter environmentImporter,
        DirectionalLight directionalLight,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        double exposure,
        ToneMapOperator toneMapper,
        double observerHeightM,
        Vector3 initialSunDirectionWorld,
        TimeSpan? ambientRebakeInterval = null
    )
    {
        ArgumentNullException.ThrowIfNull(gl);
        ArgumentNullException.ThrowIfNull(baker);
        ArgumentNullException.ThrowIfNull(atmosphere);
        ArgumentNullException.ThrowIfNull(skyTexture);
        ArgumentNullException.ThrowIfNull(environmentLight);
        ArgumentNullException.ThrowIfNull(environmentImporter);
        ArgumentNullException.ThrowIfNull(directionalLight);
        if (initialSunDirectionWorld.LengthSquared() < 1e-12f)
            throw new ArgumentException(
                "initialSunDirectionWorld must be nonzero.",
                nameof(initialSunDirectionWorld)
            );

        _gl = gl;
        _baker = baker;
        _atmosphere = atmosphere;
        _skyTexture = skyTexture;
        _environmentLight = environmentLight;
        _environmentImporter = environmentImporter;
        _directionalLight = directionalLight;
        _range = range;
        _cmf = cmf;
        _exposure = exposure;
        _toneMapper = toneMapper;
        _observerHeightM = observerHeightM;
        _ambientRebakeInterval = ambientRebakeInterval ?? DefaultAmbientRebakeInterval;

        SunDirectionWorld = Vector3.Normalize(initialSunDirectionWorld);
    }

    /// <summary>Moves the sun to <paramref name="direction"/> (normalized internally):
    /// rebakes the sky dome and updates the direct light immediately, and marks the ambient
    /// IBL dirty for <see cref="Update"/> to rebake once it's due. A near-zero-length
    /// <paramref name="direction"/> is ignored (keeps the previous sun).</summary>
    public void SetSunDirection(Vector3 direction)
    {
        if (direction.LengthSquared() < 1e-12f)
            return;

        SunDirectionWorld = Vector3.Normalize(direction);

        _skyTexture.Rebake(_baker, _atmosphere, SunDirectionWorld, _observerHeightM);

        var sunCosZenith = Vector3.Dot(SunDirectionWorld, Vector3.UnitY);
        _directionalLight.DirectionWorld = SunDirectionWorld;
        _directionalLight.Illuminant = _atmosphere.DirectSunIrradiance(
            _observerHeightM,
            sunCosZenith
        );

        _ambientDirty = true;
    }

    /// <summary>Call once per frame with the frame's delta time. Rebakes the throttled
    /// ambient IBL only if the sun has moved since the last rebake (<see cref="SetSunDirection"/>
    /// was called) and at least <see cref="AmbientRebakeInterval"/> has elapsed since the
    /// last one -- an idle sun costs nothing beyond this check.</summary>
    public void Update(double deltaTimeSeconds)
    {
        _secondsSinceAmbientRebake += deltaTimeSeconds;
        if (!_ambientDirty || _secondsSinceAmbientRebake < _ambientRebakeInterval.TotalSeconds)
            return;

        var image = AtmosphereEnvironmentImage.Bake(
            _gl,
            _baker,
            _range,
            SunDirectionWorld,
            _observerHeightM,
            _cmf,
            _exposure,
            _toneMapper
        );
        _environmentLight.ReplaceTextures(_environmentImporter.BuildFromImage(image));

        _ambientDirty = false;
        _secondsSinceAmbientRebake = 0.0;
    }

    /// <summary>Pure math, GL-free: builds a normalized world-space direction from an
    /// elevation angle above the horizon and an azimuth angle around the up axis (both
    /// radians), the natural parameterization for a UI/input-driven sun (e.g. <c>Program</c>'s
    /// arrow-key handling) -- matches <see cref="AtmosphereSkyTexture.ComputeViewParameters"/>'s
    /// Y-up world convention: <c>elevation = asin(direction.Y)</c>,
    /// <c>azimuth = atan2(direction.X, direction.Z)</c> is this method's exact inverse.</summary>
    public static Vector3 DirectionFromElevationAzimuth(
        double elevationRadians,
        double azimuthRadians
    )
    {
        var cosElevation = Math.Cos(elevationRadians);
        return new Vector3(
            (float)(cosElevation * Math.Sin(azimuthRadians)),
            (float)Math.Sin(elevationRadians),
            (float)(cosElevation * Math.Cos(azimuthRadians))
        );
    }
}
