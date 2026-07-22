using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// The clear-sky ray march shared by <see cref="TransmittanceLut"/>, <see cref="MultipleScatteringLut"/>,
/// and <see cref="ClearSkyAtmosphere.SkyRadiance"/> -- ported from S. Hillaire's
/// <c>IntegrateScatteredLuminance</c> (<c>github.com/sebh/UnrealEngineSkyAtmosphere</c>,
/// <c>Resources/RenderSkyRayMarching.hlsl</c>), adapted to march per spectral band instead
/// of RGB. A free-standing static class (not an instance method on
/// <see cref="ClearSkyAtmosphere"/>) so <see cref="TransmittanceLut.Build"/> can run before
/// a <see cref="ClearSkyAtmosphere"/> instance finishes constructing -- no back-reference to
/// the not-yet-built atmosphere, every input is an explicit parameter.
/// </summary>
internal static class AtmosphereRayMarch
{
    /// <summary>Result of one <see cref="IntegrateScatteredLuminance"/> call: accumulated
    /// inscattered radiance, optical depth, remaining throughput (transmittance) along the
    /// whole path, and (only meaningful when built with <c>multipleScatteringLut: null</c>)
    /// the "scattering as if inbound radiance were 1" accumulator <see cref="MultipleScatteringLut"/>
    /// uses to estimate orders-of-scattering >= 2.</summary>
    public readonly record struct ScatterResult(
        SpectralDistribution L,
        SpectralDistribution OpticalDepth,
        SpectralDistribution Transmittance,
        SpectralDistribution MultiScatAs1
    );

    /// <summary>Builds a <see cref="TransmittanceLut"/> grid cell: accumulated extinction
    /// optical depth from (<paramref name="heightM"/>, <paramref name="cosZenith"/>) to the
    /// top of the atmosphere, exponentiated into transmittance. Simpler than
    /// <see cref="IntegrateScatteredLuminance"/> -- no phase/shadow/multi-scatter/ground
    /// bookkeeping, since only the accumulated extinction matters here.</summary>
    public static SpectralDistribution IntegrateOpticalDepthOnly(
        SpectralRange range,
        SpectralDistribution rayleighCoefficientAtSeaLevel,
        SpectralDistribution ozoneAbsorptionAtPeakDensity,
        double heightM,
        double cosZenith,
        int sampleCount
    )
    {
        var origin = new Vec3d(0.0, 0.0, heightM + AtmosphereMedium.BottomRadiusM);
        var sinZenith = Math.Sqrt(Math.Max(0.0, 1.0 - cosZenith * cosZenith));
        var dir = new Vec3d(sinZenith, 0.0, cosZenith);

        var tTop = AtmosphereMedium.RaySphereIntersectNearest(
            origin,
            dir,
            AtmosphereMedium.TopRadiusM
        );
        if (tTop < 0.0)
            return SpectralDistribution.Constant(range, 0.0);

        // Clip at the ground the same way IntegrateScatteredLuminance's tMax does -- a
        // downward-pointing direction must not march through the interior of the planet
        // (medium coefficients are only meaningful for height >= 0).
        var tBottom = RayGroundIntersectNearest(origin, dir);
        var tMax = tBottom >= 0.0 ? Math.Min(tBottom, tTop) : tTop;

        var opticalDepth = SpectralDistribution.Constant(range, 0.0);
        var t = 0.0;
        for (var s = 0; s < sampleCount; s++)
        {
            var newT = tMax * (s + 0.5) / sampleCount;
            var dt = newT - t;
            t = newT;

            var p = origin + dir * t;
            var medium = AtmosphereMedium.Sample(
                range,
                rayleighCoefficientAtSeaLevel,
                ozoneAbsorptionAtPeakDensity,
                p.Length - AtmosphereMedium.BottomRadiusM
            );
            opticalDepth += medium.Extinction * dt;
        }

        return ExpNegate(opticalDepth);
    }

    /// <summary>The core ray march: single + multiple scattering, planet self-shadowing,
    /// and (if <paramref name="ground"/> and the ray hits the ground sphere) the Lambertian
    /// ground bounce. <paramref name="multipleScatteringLut"/> is <c>null</c> while
    /// <see cref="MultipleScatteringLut.Build"/> is estimating orders-of-scattering >= 2 (it
    /// must never read its own not-yet-complete table); it is the finished table for every
    /// other caller.</summary>
    public static ScatterResult IntegrateScatteredLuminance(
        SpectralRange range,
        SpectralDistribution rayleighCoefficientAtSeaLevel,
        SpectralDistribution ozoneAbsorptionAtPeakDensity,
        SpectralDistribution groundAlbedo,
        TransmittanceLut transmittanceLut,
        MultipleScatteringLut? multipleScatteringLut,
        Vec3d origin,
        Vec3d dir,
        Vec3d sunDir,
        bool ground,
        int sampleCount,
        bool useAnalyticPhase,
        SpectralDistribution globalIlluminant
    )
    {
        var zero = SpectralDistribution.Constant(range, 0.0);
        var one = SpectralDistribution.Constant(range, 1.0);

        var tBottom = RayGroundIntersectNearest(origin, dir);
        var tTop = AtmosphereMedium.RaySphereIntersectNearest(
            origin,
            dir,
            AtmosphereMedium.TopRadiusM
        );

        double tMax;
        if (tBottom < 0.0)
        {
            if (tTop < 0.0)
                return new ScatterResult(zero, zero, one, zero);
            tMax = tTop;
        }
        else
        {
            tMax = tTop >= 0.0 ? Math.Min(tBottom, tTop) : tBottom;
        }

        var mu = sunDir.Dot(dir);
        var rayleighPhase = AtmosphereMedium.RayleighPhase(mu);
        var miePhase = AtmosphereMedium.CornetteShanksMiePhase(AtmosphereMedium.MiePhaseG, -mu);
        const double isotropicPhase = 1.0 / (4.0 * Math.PI);

        var l = zero;
        var throughput = one;
        var opticalDepth = zero;
        var multiScatAs1 = zero;
        var t = 0.0;

        for (var s = 0; s < sampleCount; s++)
        {
            var newT = tMax * (s + 0.3) / sampleCount;
            var dt = newT - t;
            t = newT;

            var p = origin + dir * t;
            var height = p.Length - AtmosphereMedium.BottomRadiusM;
            var medium = AtmosphereMedium.Sample(
                range,
                rayleighCoefficientAtSeaLevel,
                ozoneAbsorptionAtPeakDensity,
                height
            );

            var sampleOpticalDepth = medium.Extinction * dt;
            var sampleTransmittance = ExpNegate(sampleOpticalDepth);
            opticalDepth += sampleOpticalDepth;

            var up = p * (1.0 / p.Length);
            var sunZenithCosAngleAtP = sunDir.Dot(up);
            var transmittanceToSun = transmittanceLut.Sample(height, sunZenithCosAngleAtP);

            var phaseTimesScattering = useAnalyticPhase
                ? medium.ScatteringMie * miePhase + medium.ScatteringRayleigh * rayleighPhase
                : medium.Scattering * isotropicPhase;

            var tEarth = AtmosphereMedium.RaySphereIntersectNearest(
                p + up * AtmosphereMedium.PlanetRadiusOffsetM,
                sunDir,
                AtmosphereMedium.BottomRadiusM
            );
            var earthShadow = tEarth >= 0.0 ? 0.0 : 1.0;

            var multiScatteredLuminance =
                multipleScatteringLut?.Sample(height, sunZenithCosAngleAtP) ?? zero;

            var s0 =
                globalIlluminant
                * (
                    transmittanceToSun * phaseTimesScattering * earthShadow
                    + multiScatteredLuminance * medium.Scattering
                );
            var sInt = ElementwiseDivideWithZeroGuard(
                s0 - s0 * sampleTransmittance,
                medium.Extinction,
                s0,
                dt
            );
            l += throughput * sInt;

            var ms = medium.Scattering;
            var msInt = ElementwiseDivideWithZeroGuard(
                ms - ms * sampleTransmittance,
                medium.Extinction,
                ms,
                dt
            );
            multiScatAs1 += throughput * msInt;

            throughput *= sampleTransmittance;
        }

        if (ground && tBottom > 0.0 && tMax == tBottom)
        {
            var p = origin + dir * tBottom;
            var up = p * (1.0 / p.Length);
            var sunZenithCosAngleAtGround = sunDir.Dot(up);
            var transmittanceToSun = transmittanceLut.Sample(0.0, sunZenithCosAngleAtGround);
            var nDotL = Math.Clamp(up.Dot(sunDir), 0.0, 1.0);
            l +=
                globalIlluminant
                * transmittanceToSun
                * throughput
                * groundAlbedo
                * (nDotL / Math.PI);
        }

        return new ScatterResult(l, opticalDepth, throughput, multiScatAs1);
    }

    /// <summary>Ray-sphere intersection against the ground (<see cref="AtmosphereMedium.BottomRadiusM"/>),
    /// with <paramref name="origin"/> nudged outward along its own radial direction by
    /// <see cref="AtmosphereMedium.PlanetRadiusOffsetM"/> first. Without this nudge, an
    /// origin sitting exactly on the ground sphere (e.g. a ray march starting at height 0)
    /// self-intersects at t=0 even when <paramref name="dir"/> points away from the
    /// surface, incorrectly clipping the whole march to zero length. The nudge (1cm) is
    /// negligible against the atmosphere's kilometer scale, so it never masks a genuine
    /// near-grazing ground intersection.</summary>
    private static double RayGroundIntersectNearest(Vec3d origin, Vec3d dir) =>
        AtmosphereMedium.RaySphereIntersectNearest(
            origin + origin.Normalized * AtmosphereMedium.PlanetRadiusOffsetM,
            dir,
            AtmosphereMedium.BottomRadiusM
        );

    private static SpectralDistribution ExpNegate(SpectralDistribution opticalDepth)
    {
        var result = new double[opticalDepth.Count];
        for (var i = 0; i < result.Length; i++)
            result[i] = Math.Exp(-opticalDepth[i]);
        return new SpectralDistribution(opticalDepth.Range, result);
    }

    /// <summary>Elementwise <paramref name="numerator"/> / <paramref name="denominator"/>,
    /// falling back to <paramref name="zeroExtinctionNumeratorSource"/> * <paramref name="dt"/>
    /// per band where <paramref name="denominator"/> is exactly zero -- the limit of
    /// <c>(x - x*e^(-e*dt))/e</c> as extinction <c>e -> 0</c> is <c>x*dt</c>. Earth's medium
    /// constants never actually hit zero extinction; this only guards degenerate inputs.</summary>
    private static SpectralDistribution ElementwiseDivideWithZeroGuard(
        SpectralDistribution numerator,
        SpectralDistribution denominator,
        SpectralDistribution zeroExtinctionNumeratorSource,
        double dt
    )
    {
        var result = new double[numerator.Count];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] =
                denominator[i] == 0.0
                    ? zeroExtinctionNumeratorSource[i] * dt
                    : numerator[i] / denominator[i];
        }
        return new SpectralDistribution(numerator.Range, result);
    }
}
