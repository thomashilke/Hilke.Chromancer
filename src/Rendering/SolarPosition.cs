using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// The sun's elevation/azimuth angle pair, in the same convention
/// <see cref="AtmosphereSunController.DirectionFromElevationAzimuth"/> consumes.
/// </summary>
internal readonly record struct SolarAngles(double ElevationRadians, double AzimuthRadians);

/// <summary>
/// Pure-math, GL-free conversion from a "where on Earth, what time of day" description —
/// the vocabulary <see cref="ClearSkyEnvironment.SetSunPosition"/> exposes — into the sun
/// elevation/azimuth pair <see cref="AtmosphereSunController"/> actually consumes.
///
/// Deliberately a simplified equinox model (solar declination fixed at 0, i.e. the sun's
/// path exactly follows the celestial equator): the renderer has no calendar/season
/// concept anywhere else, so a full year-aware ephemeris would be precision nobody asked
/// for. <see cref="FromLatitudeAndTimeOfDay"/>'s elevation formula is still the genuine
/// closed-form equinox solar-altitude equation
/// $\sin(\text{elevation}) = \cos(\text{latitude})\cos(H)$ (declination-zero case of the
/// general $\sin(\text{elevation}) = \sin(\varphi)\sin(\delta) + \cos(\varphi)\cos(\delta)\cos(H)$
/// formula, $H$ the hour angle) — not an ad hoc curve — so latitude and time of day both
/// move the sun the physically expected way (overhead at solar noon at the equator,
/// grazing the horizon at the poles, exactly half the day above the horizon everywhere).
///
/// Azimuth has no independent meaning to check against here: this renderer's world has no
/// defined geographic "north" (see <see cref="AtmosphereSunController.DirectionFromElevationAzimuth"/>'s
/// azimuth convention, which is just an arbitrary angle around the world's +Y up axis), so
/// azimuth is simply set to the hour angle itself — the sun sweeps monotonically around the
/// horizon as the day progresses, wrapping once every 24 hours, which is all a caller
/// without a compass reference can observe or rely on.
/// </summary>
internal static class SolarPosition
{
    /// <summary>Converts <paramref name="latitudeDegrees"/> (-90 south pole .. +90 north
    /// pole) and <paramref name="timeOfDayHours"/> (0..24, 12 = solar noon) into an
    /// equinox-approximation sun elevation/azimuth pair.</summary>
    public static SolarAngles FromLatitudeAndTimeOfDay(
        double latitudeDegrees,
        double timeOfDayHours
    )
    {
        if (latitudeDegrees is < -90.0 or > 90.0)
            throw new ArgumentOutOfRangeException(
                nameof(latitudeDegrees),
                "latitudeDegrees must be in [-90, 90]."
            );

        var latitudeRadians = latitudeDegrees * Math.PI / 180.0;
        // Hour angle: 15 degrees (pi/12 radians) per hour away from solar noon, the
        // standard definition (Earth's ~360deg/24h rotation rate).
        var hourAngleRadians = (timeOfDayHours - 12.0) * (Math.PI / 12.0);

        var elevationRadians = Math.Asin(
            Math.Clamp(Math.Cos(latitudeRadians) * Math.Cos(hourAngleRadians), -1.0, 1.0)
        );

        return new SolarAngles(elevationRadians, hourAngleRadians);
    }
}
