using System;
using System.IO;
using System.Numerics;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// Loads and evaluates a MERL BRDF database <c>.binary</c> file (Matusik et al. 2003). Ports
/// MERL's own reference reader/evaluator (<c>BRDFRead.cpp</c>, bundled with the dataset at
/// <c>assets/datasets/MERL-BRDF-Database/code/BRDFRead.cpp</c>) verbatim, in <see cref="double"/>
/// precision throughout so index-boundary rounding matches the reference exactly. File
/// format is fixed, not generalized: a 12-byte header of three little-endian <see
/// cref="int"/>s that must equal (90, 90, 180), followed by 90*90*180*3 little-endian <see
/// cref="double"/> values — three contiguous per-channel blocks (R, G, B) of 90*90*180
/// reflectance samples each, indexed by the Rusinkiewicz half-vector/difference-vector
/// angle parameterization.
/// </summary>
public sealed class MerlBrdf
{
    public const int ThetaHalfSamples = 90;
    public const int ThetaDiffSamples = 90;

    // Half of a full 360-degree turn around the difference vector — the other half is
    // folded in via Helmholtz reciprocity (phi_diff -> phi_diff + pi is the same BRDF
    // value), see PhiDiffIndex.
    public const int PhiDiffSamples = 180;

    private const double RedScale = 1.0 / 1500.0;
    private const double GreenScale = 1.15 / 1500.0;
    private const double BlueScale = 1.66 / 1500.0;

    private const int SamplesPerChannel = ThetaHalfSamples * ThetaDiffSamples * PhiDiffSamples; // 1,458,000

    private readonly double[] _data; // length 3 * SamplesPerChannel: R block, G block, B block

    private MerlBrdf(double[] data)
    {
        _data = data;
    }

    /// <summary>
    /// Reads a MERL <c>.binary</c> file. Throws <see cref="InvalidDataException"/> if the
    /// header's dimensions don't match the fixed 90x90x180 MERL layout.
    /// </summary>
    public static MerlBrdf Load(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);

        var dim0 = reader.ReadInt32();
        var dim1 = reader.ReadInt32();
        var dim2 = reader.ReadInt32();
        var n = dim0 * dim1 * dim2;
        if (n != SamplesPerChannel)
            throw new InvalidDataException(
                $"'{path}': expected {ThetaHalfSamples}x{ThetaDiffSamples}x{PhiDiffSamples} "
                    + $"MERL BRDF dimensions ({SamplesPerChannel} entries/channel), got "
                    + $"{dim0}x{dim1}x{dim2} ({n})."
            );

        var data = new double[3 * n];
        for (var i = 0; i < data.Length; i++)
            data[i] = reader.ReadDouble();

        return new MerlBrdf(data);
    }

    /// <summary>
    /// Evaluates the measured reflectance for a given incident/outgoing direction pair
    /// around macro-surface normal <paramref name="n"/> (all unit vectors sharing a frame,
    /// same convention as <c>Materials.MicrofacetBrdf.Evaluate</c>). Returns (0, 0, 0) below
    /// the horizon.
    /// </summary>
    public (double R, double G, double B) Evaluate(Vector3 wi, Vector3 wo, Vector3 n)
    {
        var cosThetaI = Vector3.Dot(wi, n);
        var cosThetaO = Vector3.Dot(wo, n);
        if (cosThetaI <= 0.0 || cosThetaO <= 0.0)
            return (0.0, 0.0, 0.0);

        // Arbitrary orthonormal tangent frame around n -- the isotropic BRDF doesn't care
        // about the absolute azimuth reference, only that wi/wo are expressed consistently
        // in the same frame.
        var helper = MathF.Abs(n.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitX;
        var tangent = Vector3.Normalize(Vector3.Cross(helper, n));
        var bitangent = Vector3.Cross(n, tangent);

        var (thetaIn, phiIn) = ToLocalSpherical(wi, n, tangent, bitangent);
        var (thetaOut, phiOut) = ToLocalSpherical(wo, n, tangent, bitangent);

        var (thetaHalf, thetaDiff, phiDiff) = StdCoordsToHalfDiffCoords(
            thetaIn,
            phiIn,
            thetaOut,
            phiOut
        );

        var index =
            PhiDiffIndex(phiDiff)
            + ThetaDiffIndex(thetaDiff) * PhiDiffSamples
            + ThetaHalfIndex(thetaHalf) * PhiDiffSamples * ThetaDiffSamples;

        var r = Math.Max(0.0, _data[index] * RedScale);
        var g = Math.Max(0.0, _data[index + SamplesPerChannel] * GreenScale);
        var b = Math.Max(0.0, _data[index + 2 * SamplesPerChannel] * BlueScale);
        return (r, g, b);
    }

    private static (double Theta, double Phi) ToLocalSpherical(
        Vector3 w,
        Vector3 n,
        Vector3 tangent,
        Vector3 bitangent
    )
    {
        var cosTheta = Math.Clamp((double)Vector3.Dot(w, n), -1.0, 1.0);
        var theta = Math.Acos(cosTheta);
        var phi = Math.Atan2((double)Vector3.Dot(w, bitangent), (double)Vector3.Dot(w, tangent));
        return (theta, phi);
    }

    // Port of MERL's std_coords_to_half_diff_coords: converts (thetaIn, phiIn, thetaOut,
    // phiOut) into the Rusinkiewicz half-vector/difference-vector parameterization
    // (thetaHalf, thetaDiff, phiDiff) the on-disk table is indexed by. Uses its own local
    // (X, Y, Z) convention with Z as the "normal" axis -- independent of the Y-up frame one
    // level up in Evaluate.
    private static (double ThetaHalf, double ThetaDiff, double PhiDiff) StdCoordsToHalfDiffCoords(
        double thetaIn,
        double phiIn,
        double thetaOut,
        double phiOut
    )
    {
        var inVec = Normalize(
            new Vector3D(
                Math.Sin(thetaIn) * Math.Cos(phiIn),
                Math.Sin(thetaIn) * Math.Sin(phiIn),
                Math.Cos(thetaIn)
            )
        );
        var outVec = Normalize(
            new Vector3D(
                Math.Sin(thetaOut) * Math.Cos(phiOut),
                Math.Sin(thetaOut) * Math.Sin(phiOut),
                Math.Cos(thetaOut)
            )
        );

        var half = Normalize(
            new Vector3D(
                (inVec.X + outVec.X) / 2.0,
                (inVec.Y + outVec.Y) / 2.0,
                (inVec.Z + outVec.Z) / 2.0
            )
        );

        var thetaHalf = Math.Acos(Math.Clamp(half.Z, -1.0, 1.0));
        var phiHalf = Math.Atan2(half.Y, half.X);

        var normalAxis = new Vector3D(0.0, 0.0, 1.0);
        var biNormalAxis = new Vector3D(0.0, 1.0, 0.0);

        var temp = RotateVector(inVec, normalAxis, -phiHalf);
        var diff = RotateVector(temp, biNormalAxis, -thetaHalf);

        var thetaDiff = Math.Acos(Math.Clamp(diff.Z, -1.0, 1.0));
        var phiDiff = Math.Atan2(diff.Y, diff.X);

        return (thetaHalf, thetaDiff, phiDiff);
    }

    private readonly record struct Vector3D(double X, double Y, double Z);

    private static Vector3D Normalize(Vector3D v)
    {
        var len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return new Vector3D(v.X / len, v.Y / len, v.Z / len);
    }

    // Rodrigues' rotation formula; axis must already be a unit vector.
    private static Vector3D RotateVector(Vector3D v, Vector3D axis, double angle)
    {
        var cosA = Math.Cos(angle);
        var sinA = Math.Sin(angle);

        var outX = v.X * cosA;
        var outY = v.Y * cosA;
        var outZ = v.Z * cosA;

        var dot = axis.X * v.X + axis.Y * v.Y + axis.Z * v.Z;
        var temp = dot * (1.0 - cosA);
        outX += axis.X * temp;
        outY += axis.Y * temp;
        outZ += axis.Z * temp;

        var crossX = axis.Y * v.Z - axis.Z * v.Y;
        var crossY = axis.Z * v.X - axis.X * v.Z;
        var crossZ = axis.X * v.Y - axis.Y * v.X;
        outX += crossX * sinA;
        outY += crossY * sinA;
        outZ += crossZ * sinA;

        return new Vector3D(outX, outY, outZ);
    }

    // theta_half: nonlinear (denser near mirror reflection). In [0, pi/2] -> index [0, 89].
    private static int ThetaHalfIndex(double thetaHalf)
    {
        if (thetaHalf <= 0.0)
            return 0;

        var thetaHalfDeg = thetaHalf / (Math.PI / 2.0) * ThetaHalfSamples;
        var idx = (int)Math.Sqrt(thetaHalfDeg * ThetaHalfSamples);
        return Math.Clamp(idx, 0, ThetaHalfSamples - 1);
    }

    // theta_diff: linear. In [0, pi/2] -> index [0, 89].
    private static int ThetaDiffIndex(double thetaDiff)
    {
        var idx = (int)(thetaDiff / (Math.PI / 2.0) * ThetaDiffSamples);
        return Math.Clamp(idx, 0, ThetaDiffSamples - 1);
    }

    // phi_diff: linear, folded by reciprocity. In (-pi, pi] -> index [0, 179].
    private static int PhiDiffIndex(double phiDiff)
    {
        if (phiDiff < 0.0)
            phiDiff += Math.PI; // reciprocity: BRDF unchanged under phiDiff -> phiDiff + pi

        var idx = (int)(phiDiff / Math.PI * PhiDiffSamples);
        return Math.Clamp(idx, 0, PhiDiffSamples - 1);
    }
}
