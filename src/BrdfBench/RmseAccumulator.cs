using System;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>Accumulates squared residuals and reports their root-mean-square. Backs every
/// metric in the report (<see cref="BrdfComparisonRow"/>) — raw-BRDF, render, and the
/// Löw et al. weighted log-error alike, all reduce to "add a residual, read back an
/// RMSE".</summary>
public struct RmseAccumulator
{
    private double _sumSquares;
    private int _count;

    public void Add(double residual)
    {
        _sumSquares += residual * residual;
        _count++;
    }

    public readonly double Rmse => _count == 0 ? double.NaN : Math.Sqrt(_sumSquares / _count);
}
