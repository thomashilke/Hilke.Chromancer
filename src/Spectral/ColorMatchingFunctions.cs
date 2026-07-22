using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// The CIE 1931 2-degree standard observer color-matching functions (x̄, ȳ, z̄), sampled on
/// a specific <see cref="SpectralRange"/>. Produced by <see cref="CieObserver"/>.
/// </summary>
public readonly struct ColorMatchingFunctions
{
    public SpectralRange Range { get; }
    public SpectralDistribution XBar { get; }
    public SpectralDistribution YBar { get; }
    public SpectralDistribution ZBar { get; }

    public ColorMatchingFunctions(
        SpectralDistribution xBar,
        SpectralDistribution yBar,
        SpectralDistribution zBar
    )
    {
        if (xBar.Range != yBar.Range || xBar.Range != zBar.Range)
            throw new ArgumentException("xBar, yBar and zBar must share the same SpectralRange.");

        Range = xBar.Range;
        XBar = xBar;
        YBar = yBar;
        ZBar = zBar;
    }

    /// <summary>
    /// Integrates a spectral quantity against the color-matching functions:
    /// $X = \sum_\lambda S(\lambda)\bar{x}(\lambda)\Delta\lambda$, $Y = \sum_\lambda S(\lambda)\bar{y}(\lambda)\Delta\lambda$, $Z = \sum_\lambda S(\lambda)\bar{z}(\lambda)\Delta\lambda$. <paramref name="spectral"/>
    /// must share this instance's <see cref="SpectralRange"/>.
    /// </summary>
    public CieXyz Integrate(SpectralDistribution spectral)
    {
        if (spectral.Range != Range)
            throw new InvalidOperationException(
                $"Spectral quantity range {spectral.Range} does not match color-matching function range {Range}."
            );

        return new CieXyz(
            (spectral * XBar).Integrate(),
            (spectral * YBar).Integrate(),
            (spectral * ZBar).Integrate()
        );
    }
}
