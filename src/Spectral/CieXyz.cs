using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// CIE 1931 XYZ tristimulus values. Carries whatever physical unit the spectral quantity
/// it was integrated from carried (e.g. $\mathrm{W \cdot sr^{-1} \cdot m^{-2}}$ when integrated from spectral radiance
/// in $\mathrm{W \cdot sr^{-1} \cdot m^{-2} \cdot nm^{-1}}$) — this is deliberately still radiometric, not yet a display color.
/// </summary>
public readonly struct CieXyz : IEquatable<CieXyz>
{
    public double X { get; }
    public double Y { get; }
    public double Z { get; }

    public CieXyz(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static CieXyz Zero { get; } = new(0.0, 0.0, 0.0);

    /// <summary>CIE luminance — the Y tristimulus value.</summary>
    public double Luminance => Y;

    /// <summary>CIE 1931 xy chromaticity coordinates. NaN when X+Y+Z is zero.</summary>
    public (double x, double y) Chromaticity
    {
        get
        {
            var sum = X + Y + Z;
            return sum == 0.0 ? (double.NaN, double.NaN) : (X / sum, Y / sum);
        }
    }

    public static CieXyz operator +(CieXyz a, CieXyz b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static CieXyz operator *(CieXyz a, double scalar) =>
        new(a.X * scalar, a.Y * scalar, a.Z * scalar);

    public static CieXyz operator *(double scalar, CieXyz a) => a * scalar;

    public bool Equals(CieXyz other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);

    public override bool Equals(object? obj) => obj is CieXyz other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(X, Y, Z);

    public override string ToString() => $"XYZ({X}, {Y}, {Z})";
}
