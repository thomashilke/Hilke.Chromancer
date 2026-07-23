using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Tabulated $n(\lambda) + i k(\lambda)$ presets for real materials. <see cref="Gold"/> and
/// <see cref="Copper"/> are sourced directly from P. B. Johnson and R. W. Christy,
/// "Optical constants of the noble metals," Phys. Rev. B 6, 4370-4379 (1972) (as
/// republished by the refractiveindex.info database) — the same "refractiveindex.info-
/// style CSV, resampled onto the render's wavelength bins at import time" pipeline
/// <see cref="ComplexIor"/> already documents. <see cref="TungstenCarbide"/> and
/// <see cref="HighSpeedSteel"/> are composite alloys with no published visible-range n/k
/// table of their own; they're approximated as a <see cref="EffectiveMedium.Bruggeman"/>
/// mix of measured elemental constituents — see each method's remarks for the specific
/// assumptions. All measured points are unevenly spaced in wavelength; every accessor here
/// linearly interpolates them onto whatever <see cref="SpectralRange"/> the caller
/// requests.
/// </summary>
public static class MeasuredIorPresets
{
    // (wavelength nm, n, k), Johnson & Christy 1972, restricted to 367.9-821.1 nm — a
    // window that fully covers the renderer's default 380-780 nm range with no
    // extrapolation needed at either edge.
    private static readonly (double Nm, double N, double K)[] GoldSamples =
    {
        (367.9, 1.48, 1.895),
        (381.5, 1.46, 1.933),
        (397.4, 1.47, 1.952),
        (413.3, 1.46, 1.958),
        (430.5, 1.45, 1.948),
        (450.9, 1.38, 1.914),
        (471.4, 1.31, 1.849),
        (495.9, 1.04, 1.833),
        (520.9, 0.62, 2.081),
        (548.6, 0.43, 2.455),
        (582.1, 0.29, 2.863),
        (616.8, 0.21, 3.272),
        (659.5, 0.14, 3.697),
        (704.5, 0.13, 4.103),
        (756.0, 0.14, 4.542),
        (821.1, 0.16, 5.083),
    };

    private static readonly (double Nm, double N, double K)[] CopperSamples =
    {
        (367.9, 1.36, 1.975),
        (381.5, 1.33, 2.045),
        (397.4, 1.32, 2.116),
        (413.3, 1.28, 2.207),
        (430.5, 1.25, 2.305),
        (450.9, 1.24, 2.397),
        (471.4, 1.25, 2.483),
        (495.9, 1.22, 2.564),
        (520.9, 1.18, 2.608),
        (548.6, 1.02, 2.577),
        (582.1, 0.70, 2.704),
        (616.8, 0.30, 3.205),
        (659.5, 0.22, 3.747),
        (704.5, 0.21, 4.205),
        (756.0, 0.24, 4.665),
        (821.1, 0.26, 5.180),
    };

    // (wavelength nm, n, k), P. B. Johnson and R. W. Christy, "Optical constants of
    // transition metals: Ti, V, Cr, Mn, Fe, Co, Ni, and Pd," Phys. Rev. B 9, 5056-5070
    // (1974), restricted to 368-821 nm.
    private static readonly (double Nm, double N, double K)[] CobaltSamples =
    {
        (368.0, 1.50, 2.71),
        (381.0, 1.53, 2.82),
        (397.0, 1.57, 2.93),
        (413.0, 1.61, 3.05),
        (431.0, 1.67, 3.17),
        (451.0, 1.74, 3.28),
        (471.0, 1.81, 3.41),
        (496.0, 1.88, 3.55),
        (521.0, 1.97, 3.68),
        (549.0, 2.05, 3.82),
        (582.0, 2.13, 3.96),
        (617.0, 2.19, 4.11),
        (659.0, 2.25, 4.27),
        (704.0, 2.31, 4.45),
        (756.0, 2.40, 4.64),
        (821.0, 2.53, 4.88),
    };

    // (wavelength nm, n, k), P. B. Johnson and R. W. Christy, "Optical constants of
    // transition metals: Ti, V, Cr, Mn, Fe, Co, Ni, and Pd," Phys. Rev. B 9, 5056-5070
    // (1974) -- same source/grid as CobaltSamples/IronSamples above, restricted to 368-821 nm.
    private static readonly (double Nm, double N, double K)[] ChromiumSamples =
    {
        (368.0, 1.87, 2.69),
        (381.0, 1.92, 2.74),
        (397.0, 2.00, 2.83),
        (413.0, 2.08, 2.93),
        (431.0, 2.19, 3.04),
        (451.0, 2.33, 3.14),
        (471.0, 2.51, 3.24),
        (496.0, 2.75, 3.30),
        (521.0, 2.94, 3.33),
        (549.0, 3.18, 3.33),
        (582.0, 3.22, 3.30),
        (617.0, 3.17, 3.30),
        (659.0, 3.09, 3.34),
        (704.0, 3.05, 3.39),
        (756.0, 3.08, 3.42),
        (821.0, 3.20, 3.48),
    };

    // (wavelength nm, n, k), Johnson & Christy 1974 (same reference/grid as Chromium above),
    // restricted to 368-821 nm.
    private static readonly (double Nm, double N, double K)[] NickelSamples =
    {
        (368.0, 1.70, 2.40),
        (381.0, 1.72, 2.48),
        (397.0, 1.72, 2.57),
        (413.0, 1.70, 2.69),
        (431.0, 1.71, 2.82),
        (451.0, 1.73, 2.95),
        (471.0, 1.78, 3.09),
        (496.0, 1.82, 3.25),
        (521.0, 1.85, 3.42),
        (549.0, 1.92, 3.61),
        (582.0, 1.96, 3.80),
        (617.0, 1.99, 4.02),
        (659.0, 1.99, 4.26),
        (704.0, 2.06, 4.50),
        (756.0, 2.13, 4.73),
        (821.0, 2.26, 4.97),
    };

    // (wavelength nm, n, k), A. D. Rakic, "Algorithm for the determination of intrinsic
    // optical constants of metal films: application to aluminum," Appl. Opt. 34, 4755-4767
    // (1995) (as republished by the refractiveindex.info database), restricted to the
    // (irregularly spaced) native points spanning 364.66-815.69 nm.
    private static readonly (double Nm, double N, double K)[] AluminiumSamples =
    {
        (364.66, 0.39877, 4.3957),
        (413.28, 0.52135, 5.0008),
        (442.80, 0.60790, 5.3676),
        (476.87, 0.72780, 5.7781),
        (516.60, 0.87340, 6.2418),
        (563.57, 1.07280, 6.7839),
        (619.93, 1.36600, 7.4052),
        (652.25, 1.57240, 7.7354),
        (688.81, 1.83010, 8.0601),
        (729.32, 2.16060, 8.3565),
        (774.91, 2.61540, 8.4914),
        (794.78, 2.76750, 8.3866),
        (815.69, 2.76680, 8.2573),
    };

    // (wavelength nm, n, k), Johnson & Christy 1974 (same reference/grid as Cobalt above),
    // restricted to 368-821 nm.
    private static readonly (double Nm, double N, double K)[] IronSamples =
    {
        (368.0, 2.02, 2.43),
        (381.0, 2.12, 2.50),
        (397.0, 2.24, 2.58),
        (413.0, 2.35, 2.65),
        (431.0, 2.48, 2.71),
        (451.0, 2.59, 2.77),
        (471.0, 2.67, 2.82),
        (496.0, 2.74, 2.88),
        (521.0, 2.86, 2.91),
        (549.0, 2.95, 2.93),
        (582.0, 2.94, 2.99),
        (617.0, 2.88, 3.05),
        (659.0, 2.92, 3.10),
        (704.0, 2.86, 3.19),
        (756.0, 2.87, 3.28),
        (821.0, 2.94, 3.39),
    };

    // (wavelength nm, n, k), W. S. M. Werner, K. Glantschnig, C. Ambrosch-Draxl, "Optical
    // constants and inelastic electron-scattering data for 17 elemental metals," J. Phys.
    // Chem. Ref. Data 38, 1013-1092 (2009) — derived from REELS measurements, restricted
    // to the (irregularly spaced) native points spanning 354-827 nm.
    private static readonly (double Nm, double N, double K)[] TungstenSamples =
    {
        (354.241, 1.3270, 3.8060),
        (381.490, 1.2611, 4.5160),
        (413.281, 1.6556, 5.1025),
        (450.852, 2.2457, 5.1471),
        (495.937, 2.0777, 4.7820),
        (551.041, 1.3296, 5.2379),
        (619.921, 0.9330, 6.3712),
        (708.481, 0.8969, 7.8089),
        (826.561, 1.1957, 9.6069),
    };

    // Densities (g/cm^3) used to convert a constituent weight fraction to the volume
    // fraction EffectiveMedium.Bruggeman actually mixes on.
    private const double TungstenCarbideDensity = 15.63;
    private const double CobaltDensity = 8.90;
    private const double IronDensity = 7.87;
    private const double TungstenDensity = 19.30;

    /// <summary>Gold (Au), Johnson &amp; Christy 1972, resampled onto <paramref name="range"/>.</summary>
    public static ComplexIor Gold(SpectralRange range) => Build(GoldSamples, range);

    /// <summary>Copper (Cu), Johnson &amp; Christy 1972, resampled onto <paramref name="range"/>.</summary>
    public static ComplexIor Copper(SpectralRange range) => Build(CopperSamples, range);

    /// <summary>Chromium (Cr), Johnson &amp; Christy 1974, resampled onto <paramref name="range"/>.</summary>
    public static ComplexIor Chromium(SpectralRange range) => Build(ChromiumSamples, range);

    /// <summary>Nickel (Ni), Johnson &amp; Christy 1974, resampled onto <paramref name="range"/>.</summary>
    public static ComplexIor Nickel(SpectralRange range) => Build(NickelSamples, range);

    /// <summary>Aluminium (Al), Rakić 1995, resampled onto <paramref name="range"/>.</summary>
    public static ComplexIor Aluminium(SpectralRange range) => Build(AluminiumSamples, range);

    /// <summary>
    /// A cemented tungsten carbide ("hardmetal"), e.g. a WC-Co cutting-tool insert grade,
    /// as a Bruggeman effective-medium mix of a hard conductive phase and a cobalt binder.
    /// No published visible-range n/k table exists for the WC compound itself (unlike the
    /// elemental metals above); the hard phase is approximated here by elemental tungsten's
    /// measured optical constants (<see cref="Tungsten"/>) — a reasonable stand-in since WC
    /// is itself a metallic-conductivity compound built around a tungsten sublattice — mixed
    /// with measured cobalt (<see cref="Cobalt"/>) at the binder's actual volume fraction.
    /// <paramref name="cobaltWeightFraction"/> defaults to 0.10 (a "WC-10Co" grade, a common
    /// general-purpose cemented-carbide composition); weight fraction is converted to volume
    /// fraction via each phase's bulk density before mixing, since Co ($8.90\ \mathrm{g/cm^3}$) is
    /// considerably less dense than WC ($15.63\ \mathrm{g/cm^3}$) — a 10 wt% binder is already ~16 vol%.
    /// </summary>
    public static ComplexIor TungstenCarbide(
        SpectralRange range,
        double cobaltWeightFraction = 0.10
    )
    {
        if (cobaltWeightFraction is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(
                nameof(cobaltWeightFraction),
                "cobaltWeightFraction must be in [0, 1]."
            );

        var cobaltVolumeFraction = WeightFractionToVolumeFraction(
            cobaltWeightFraction,
            CobaltDensity,
            TungstenCarbideDensity
        );
        return EffectiveMedium.Bruggeman(Cobalt(range), Tungsten(range), cobaltVolumeFraction);
    }

    /// <summary>
    /// A tungsten-alloyed high-speed steel (e.g. an M2 grade: Fe balance with ~6% W, 5% Mo,
    /// 4% Cr, 2% V by weight), as a Bruggeman effective-medium mix of an iron matrix and its
    /// refractory carbide-forming alloying content. As with <see cref="TungstenCarbide"/>,
    /// no published visible-range n/k table exists for the alloy itself; the combined
    /// W/Mo/Cr/V carbide-forming fraction is approximated by measured elemental tungsten
    /// (<see cref="Tungsten"/>) — the dominant and optically representative alloying element,
    /// all four playing the same hard-phase role — mixed with measured iron
    /// (<see cref="Iron"/>). <paramref name="alloyingWeightFraction"/> defaults to 0.17 (the
    /// M2 grade's total W+Mo+Cr+V content), converted to volume fraction via bulk density.
    /// </summary>
    public static ComplexIor HighSpeedSteel(
        SpectralRange range,
        double alloyingWeightFraction = 0.17
    )
    {
        if (alloyingWeightFraction is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(
                nameof(alloyingWeightFraction),
                "alloyingWeightFraction must be in [0, 1]."
            );

        var alloyVolumeFraction = WeightFractionToVolumeFraction(
            alloyingWeightFraction,
            TungstenDensity,
            IronDensity
        );
        return EffectiveMedium.Bruggeman(Tungsten(range), Iron(range), alloyVolumeFraction);
    }

    /// <summary>Cobalt (Co), Johnson &amp; Christy 1974, resampled onto <paramref name="range"/>.</summary>
    private static ComplexIor Cobalt(SpectralRange range) => Build(CobaltSamples, range);

    /// <summary>Iron (Fe), Johnson &amp; Christy 1974, resampled onto <paramref name="range"/>.</summary>
    private static ComplexIor Iron(SpectralRange range) => Build(IronSamples, range);

    /// <summary>Tungsten (W), Werner et al. 2009, resampled onto <paramref name="range"/>.</summary>
    private static ComplexIor Tungsten(SpectralRange range) => Build(TungstenSamples, range);

    /// <summary>Converts a constituent's weight fraction to its volume fraction in a
    /// two-phase mix, given each phase's bulk density.</summary>
    private static double WeightFractionToVolumeFraction(
        double weightFraction1,
        double density1,
        double density2
    )
    {
        var v1 = weightFraction1 / density1;
        var v2 = (1.0 - weightFraction1) / density2;
        return v1 / (v1 + v2);
    }

    private static ComplexIor Build((double Nm, double N, double K)[] samples, SpectralRange range)
    {
        var n = SpectralDistribution.FromFunction(
            range,
            nm => Interpolate(samples, nm, static s => s.N)
        );
        var k = SpectralDistribution.FromFunction(
            range,
            nm => Interpolate(samples, nm, static s => s.K)
        );
        return new ComplexIor(n, k);
    }

    /// <summary>Piecewise-linear interpolation over an unevenly spaced (wavelength, value)
    /// table, clamped to the edge samples outside the table's range.</summary>
    private static double Interpolate(
        (double Nm, double N, double K)[] samples,
        double wavelengthNm,
        Func<(double Nm, double N, double K), double> select
    )
    {
        if (wavelengthNm <= samples[0].Nm)
            return select(samples[0]);
        if (wavelengthNm >= samples[^1].Nm)
            return select(samples[^1]);

        for (var i = 1; i < samples.Length; i++)
        {
            if (wavelengthNm > samples[i].Nm)
                continue;

            var lo = samples[i - 1];
            var hi = samples[i];
            var t = (wavelengthNm - lo.Nm) / (hi.Nm - lo.Nm);
            return select(lo) + t * (select(hi) - select(lo));
        }

        return select(samples[^1]);
    }
}
