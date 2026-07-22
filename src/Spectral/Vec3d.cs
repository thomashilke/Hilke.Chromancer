using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Minimal double-precision 3D vector used internally by <see cref="AtmosphereMedium"/> and
/// <see cref="ClearSkyAtmosphere"/>'s ray march. <see cref="System.Numerics.Vector3"/> is
/// single-precision and loses too much accuracy against a ~6.36e6 m planet radius (a float
/// has ~7 significant decimal digits, barely enough to resolve a planet's radius to the
/// nearest 10 meters); this type exists solely to carry double precision through the ray
/// march's sphere intersections and position accumulation. Internal, not a general-purpose
/// vector type for the rest of the codebase.
/// </summary>
internal readonly struct Vec3d
{
    public double X { get; }
    public double Y { get; }
    public double Z { get; }

    public Vec3d(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Vec3d operator +(Vec3d a, Vec3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vec3d operator -(Vec3d a, Vec3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Vec3d operator *(Vec3d a, double s) => new(a.X * s, a.Y * s, a.Z * s);

    public double Dot(Vec3d o) => X * o.X + Y * o.Y + Z * o.Z;

    public double Length => Math.Sqrt(Dot(this));

    public Vec3d Normalized => this * (1.0 / Length);
}
