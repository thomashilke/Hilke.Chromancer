using System;

namespace Hilke.Chromancer.Spectral;

/// <summary>
/// Upsamples an RGB reflectance color into a smooth <see cref="SigmoidPolynomial"/>
/// spectrum, following Jakob &amp; Hanika, "A Low-Dimensional Function Space for Efficient
/// Spectral Upsampling" (EGSR 2019). Rather than the paper's precomputed 3D lookup table
/// (built offline via Gauss-Newton across the whole sRGB gamut), <see cref="Fit"/> runs
/// that same Gauss-Newton optimization directly per call — the "no LUT available" path the
/// paper also describes — which keeps this self-contained at the cost of import-time (not
/// render-time) cost. Callers that upsample many pixels (see
/// <c>Hilke.Chromancer.Assets.SpectralImageSource</c>) should cache results by RGB value, since real images
/// typically reuse far fewer distinct colors than they have pixels.
/// </summary>
public static class RgbSpectralUpsampling
{
    // Linear-sRGB -> CIE XYZ (D65), IEC 61966-2-1. White (1,1,1) maps to Y=1, matching the
    // normalization Fit uses for its target (see Fit's `normalization` local).
    private static readonly double[,] LinearSrgbToXyzMatrix =
    {
        { 0.4124564, 0.3575761, 0.1804375 },
        { 0.2126729, 0.7151522, 0.0721750 },
        { 0.0193339, 0.1191920, 0.9503041 },
    };

    // Tikhonov weight on C1/C2 (not C0): CIE color-matching functions are ~0 at the extreme
    // ends of 380-780nm, so colors that don't need much spectral "shape" (neutrals, near-
    // neutrals) leave C1/C2 almost unconstrained by the XYZ-matching residual alone — without
    // a bias toward the flattest member of that metamer family, Gauss-Newton can wander to a
    // needlessly wavy solution that happens to cost about the same. This is exactly the prior
    // the paper's low-dimensional (3-coefficient) basis is meant to encode implicitly; here it
    // is made explicit as a small quadratic penalty folded into the least-squares residual.
    private const double SmoothnessWeight = 0.01;

    /// <summary>Decodes an 8-bit sRGB-encoded channel value (0-1) to linear light.</summary>
    public static double SrgbToLinear(double srgb) =>
        srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);

    /// <summary>
    /// Fits a <see cref="SigmoidPolynomial"/> reflectance spectrum that, integrated against
    /// <paramref name="illuminant"/> and <paramref name="cmf"/> on <paramref name="range"/>,
    /// reproduces (<paramref name="r"/>, <paramref name="g"/>, <paramref name="b"/>) as
    /// closely as a smooth quadratic-sigmoid spectrum can. Inputs are *linear* light already
    /// (gamma-decoded, e.g. via <see cref="SrgbToLinear"/>), each clamped to [0,1]. Saturated
    /// primaries (e.g. pure red) cannot be reproduced exactly by a smooth spectrum — the
    /// least-squares fit converges to the closest achievable spectrum instead, which is the
    /// same trade-off the reference LUT makes.
    /// </summary>
    public static SigmoidPolynomial Fit(
        double r,
        double g,
        double b,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution illuminant
    )
    {
        if (cmf.Range != range)
            throw new ArgumentException(
                "Color-matching functions must share the target SpectralRange.",
                nameof(cmf)
            );
        if (illuminant.Range != range)
            throw new ArgumentException(
                "Illuminant must share the target SpectralRange.",
                nameof(illuminant)
            );

        r = Math.Clamp(r, 0.0, 1.0);
        g = Math.Clamp(g, 0.0, 1.0);
        b = Math.Clamp(b, 0.0, 1.0);

        var target = LinearRgbToXyz(r, g, b);

        // A perfect (=1 everywhere) reflectance integrates to exactly this Y under the
        // illuminant; dividing the fitted spectrum's integral by it makes white (1,1,1)
        // reproduce Y=1, matching LinearRgbToXyz's normalization.
        var normalization = (illuminant * cmf.YBar).Integrate();

        // Start from the flat (c1=c2=0) polynomial whose sigmoid equals the target's
        // relative luminance — a well-conditioned initial guess for any hue, since it is
        // already close for near-neutral colors and Gauss-Newton handles the rest.
        var luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        var c0 = InverseSigmoid(Math.Clamp(luminance, 0.02, 0.98));
        double c1 = 0.0;
        double c2 = 0.0;

        var residual = Residual(c0, c1, c2, range, cmf, illuminant, normalization, target);
        var cost = Dot(residual, residual);
        var primaryCost = PrimaryCost(residual);

        // Levenberg-Marquardt damping: shrinks toward pure Gauss-Newton (fast) when steps
        // are improving, grows toward gradient descent (robust) when they aren't.
        var lambda = 1e-3;

        for (var iteration = 0; iteration < 64 && primaryCost > 1e-8; iteration++)
        {
            var jacobian = NumericJacobian(
                c0,
                c1,
                c2,
                range,
                cmf,
                illuminant,
                normalization,
                target
            );

            if (!TrySolveDampedNormalEquations(jacobian, residual, lambda, out var delta))
                break;

            // Trust-region safeguard: once the fit is already near-saturated (sigmoid
            // derivative ~0, e.g. white/black targets), J^T J is near-singular and an
            // undamped Gauss-Newton step can overshoot wildly even though the current cost
            // is already good. Coefficients beyond ~15 saturate the sigmoid to double
            // precision anyway, so capping the step this generously never blocks genuine
            // convergence.
            const double maxStep = 25.0;
            var deltaNorm = Math.Sqrt(
                delta[0] * delta[0] + delta[1] * delta[1] + delta[2] * delta[2]
            );
            if (deltaNorm > maxStep)
            {
                var scale = maxStep / deltaNorm;
                delta[0] *= scale;
                delta[1] *= scale;
                delta[2] *= scale;
            }

            var candidateC0 = c0 - delta[0];
            var candidateC1 = c1 - delta[1];
            var candidateC2 = c2 - delta[2];
            var candidateResidual = Residual(
                candidateC0,
                candidateC1,
                candidateC2,
                range,
                cmf,
                illuminant,
                normalization,
                target
            );
            var candidateCost = Dot(candidateResidual, candidateResidual);
            var candidatePrimaryCost = PrimaryCost(candidateResidual);

            if (candidateCost < cost)
            {
                var improved = primaryCost - candidatePrimaryCost;
                c0 = candidateC0;
                c1 = candidateC1;
                c2 = candidateC2;
                residual = candidateResidual;
                cost = candidateCost;
                primaryCost = candidatePrimaryCost;
                lambda = Math.Max(lambda * 0.5, 1e-8);

                // Relative (not absolute) stall check, judged on color-matching accuracy
                // alone (not the regularization terms — see PrimaryCost): near a degenerate/
                // unreachable exact target (e.g. flat white, only exactly matched in the
                // c0->infinity limit) cost keeps improving forever by a shrinking amount
                // without ever reaching the absolute floor above — stop once further gains
                // are marginal instead of letting coefficients wander arbitrarily far
                // chasing them.
                if (improved < Math.Max(primaryCost * 1e-2, 1e-12))
                    break;
            }
            else
            {
                lambda *= 2.0;
            }
        }

        return new SigmoidPolynomial(c0, c1, c2);
    }

    /// <summary>
    /// Fits a <see cref="SigmoidPolynomial"/> for an unbounded, non-negative linear-light
    /// illuminant/radiance triple (<paramref name="r"/>, <paramref name="g"/>,
    /// <paramref name="b"/> &gt;= 0, NOT clamped to [0,1]) -- e.g. a sky's per-texel
    /// radiance, which spans orders of magnitude <see cref="Fit"/>'s reflectance-only
    /// [0,1] domain cannot represent (a near-sun glow vs. the deep zenith blue). Follows
    /// Jakob &amp; Hanika's own "illuminant" spectrum variant (mirrored by PBRT's
    /// <c>RGBIlluminantSpectrum</c>): normalizes by <c>2*max(r,g,b)</c> -- into
    /// <see cref="Fit"/>'s domain with headroom short of the sigmoid's asymptote -- fits
    /// the spectral *shape* there via the exact same reflectance solver, and returns that
    /// normalization as a separate linear <c>Scale</c> the caller multiplies the
    /// reconstructed spectrum by. The coefficients alone stay bounded and
    /// well-conditioned; <c>Scale</c> carries the genuine dynamic range.
    /// </summary>
    public static (SigmoidPolynomial Polynomial, double Scale) FitIlluminant(
        double r,
        double g,
        double b,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution illuminant
    )
    {
        r = Math.Max(r, 0.0);
        g = Math.Max(g, 0.0);
        b = Math.Max(b, 0.0);

        var peak = Math.Max(r, Math.Max(g, b));
        if (peak <= 0.0)
            return (Fit(0.0, 0.0, 0.0, range, cmf, illuminant), 0.0);

        var scale = 2.0 * peak;
        var polynomial = Fit(r / scale, g / scale, b / scale, range, cmf, illuminant);
        return (polynomial, scale);
    }

    /// <summary>
    /// The per-band weight a shader must multiply a <see cref="Fit"/>/<see cref="FitIlluminant"/>
    /// coefficient texture's <see cref="SigmoidPolynomial"/> by, before summing against the CIE
    /// color-matching functions, to reproduce the original RGB color: <c>D65(lambda) /
    /// normalization</c>, exactly matching <see cref="Residual"/>'s own target-Y normalization
    /// convention. Only needed for spectra evaluated *directly* as final radiance with no
    /// further illuminant multiply downstream -- e.g. every environment-map coefficient
    /// texture (<c>uEnvironmentIrradiance</c>/<c>uEnvironmentRadiance</c> in
    /// <c>lambertian.glsl</c>/<c>metallic_roughness.glsl</c>), which represents baked-in
    /// radiance itself, not a reflectance later multiplied by a real scene illuminant (unlike
    /// e.g. <c>uBaseColor</c>, a material reflectance that IS multiplied by
    /// <c>uIlluminant</c> in the direct-light loop, so it can skip this weight). Omitting it
    /// does not change overall brightness (that's a single missing scalar) but shifts hue,
    /// worst for saturated colors (e.g. a clear sky's blue reads as green) since D65's
    /// spectral shape is far from flat.
    /// </summary>
    public static SpectralDistribution ReferenceIlluminantPerBand(
        SpectralRange range,
        ColorMatchingFunctions cmf
    )
    {
        if (cmf.Range != range)
            throw new ArgumentException(
                "Color-matching functions must share the target SpectralRange.",
                nameof(cmf)
            );

        var illuminant = StandardIlluminants.D65(range);
        var normalization = (illuminant * cmf.YBar).Integrate();

        Span<double> samples = stackalloc double[range.SampleCount];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = illuminant[i] / normalization;

        return new SpectralDistribution(range, samples);
    }

    private static CieXyz LinearRgbToXyz(double r, double g, double b) =>
        new(
            LinearSrgbToXyzMatrix[0, 0] * r
                + LinearSrgbToXyzMatrix[0, 1] * g
                + LinearSrgbToXyzMatrix[0, 2] * b,
            LinearSrgbToXyzMatrix[1, 0] * r
                + LinearSrgbToXyzMatrix[1, 1] * g
                + LinearSrgbToXyzMatrix[1, 2] * b,
            LinearSrgbToXyzMatrix[2, 0] * r
                + LinearSrgbToXyzMatrix[2, 1] * g
                + LinearSrgbToXyzMatrix[2, 2] * b
        );

    /// <summary>v such that Sigmoid(v) == y, i.e. the closed-form inverse of
    /// <see cref="SigmoidPolynomial.Sigmoid"/>: with u = 2y-1, v = u / sqrt(1-u^2).</summary>
    private static double InverseSigmoid(double y)
    {
        var u = Math.Clamp(2.0 * y - 1.0, -1.0 + 1e-9, 1.0 - 1e-9);
        return u / Math.Sqrt(1.0 - u * u);
    }

    /// <summary>
    /// The least-squares residual vector: 3 CIE-XYZ-matching terms plus 2 Tikhonov
    /// smoothness terms (<see cref="SmoothnessWeight"/> * C1, * C2) that gently pull toward
    /// the flattest spectrum among those the XYZ terms alone can't distinguish between.
    /// </summary>
    private static double[] Residual(
        double c0,
        double c1,
        double c2,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution illuminant,
        double normalization,
        CieXyz target
    )
    {
        var reflectance = new SigmoidPolynomial(c0, c1, c2).ToDistribution(range);
        var xyz = cmf.Integrate(reflectance * illuminant);

        return new[]
        {
            xyz.X / normalization - target.X,
            xyz.Y / normalization - target.Y,
            xyz.Z / normalization - target.Z,
            SmoothnessWeight * c1,
            SmoothnessWeight * c2,
        };
    }

    /// <summary>Squared magnitude of just the 3 CIE-XYZ-matching residual terms — i.e.
    /// <see cref="Residual"/>'s output with the trailing Tikhonov terms excluded. Used for
    /// the fit loop's convergence/stall checks so a shrinking regularization contribution
    /// can never masquerade as (or delay) reaching color-matching convergence.</summary>
    private static double PrimaryCost(double[] residual) =>
        residual[0] * residual[0] + residual[1] * residual[1] + residual[2] * residual[2];

    private static double[,] NumericJacobian(
        double c0,
        double c1,
        double c2,
        SpectralRange range,
        ColorMatchingFunctions cmf,
        SpectralDistribution illuminant,
        double normalization,
        CieXyz target
    )
    {
        const double h = 1e-4;
        var jacobian = new double[5, 3];
        Span<double> coefficients = stackalloc double[3] { c0, c1, c2 };

        for (var param = 0; param < 3; param++)
        {
            var original = coefficients[param];

            coefficients[param] = original + h;
            var plus = Residual(
                coefficients[0],
                coefficients[1],
                coefficients[2],
                range,
                cmf,
                illuminant,
                normalization,
                target
            );

            coefficients[param] = original - h;
            var minus = Residual(
                coefficients[0],
                coefficients[1],
                coefficients[2],
                range,
                cmf,
                illuminant,
                normalization,
                target
            );

            coefficients[param] = original;

            for (var residualIndex = 0; residualIndex < 5; residualIndex++)
                jacobian[residualIndex, param] =
                    (plus[residualIndex] - minus[residualIndex]) / (2.0 * h);
        }

        return jacobian;
    }

    /// <summary>Solves (J^T J + lambda*diag(J^T J)) delta = J^T r for the 3x3 system via
    /// Gaussian elimination with partial pivoting. False if the damped normal matrix is
    /// singular (only ever happens for a degenerate/zero Jacobian).</summary>
    private static bool TrySolveDampedNormalEquations(
        double[,] jacobian,
        double[] residual,
        double lambda,
        out double[] delta
    )
    {
        var residualCount = jacobian.GetLength(0);
        var jtj = new double[3, 3];
        var jtr = new double[3];

        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                var sum = 0.0;
                for (var k = 0; k < residualCount; k++)
                    sum += jacobian[k, i] * jacobian[k, j];
                jtj[i, j] = sum;
            }

            var rowSum = 0.0;
            for (var k = 0; k < residualCount; k++)
                rowSum += jacobian[k, i] * residual[k];
            jtr[i] = rowSum;
        }

        // Pure Marquardt diagonal damping (proportional to each parameter's own curvature)
        // — no fixed additive epsilon here: near a saturated/flat fit the true jtj diagonal
        // is itself tiny, and a fixed floor would dominate it and produce an oversized step
        // (the trust region in Fit's loop is what ultimately bounds that risk; Solve3x3's
        // own pivot check below is what catches genuine singularity).
        for (var i = 0; i < 3; i++)
            jtj[i, i] += lambda * jtj[i, i];

        return Solve3x3(jtj, jtr, out delta);
    }

    private static bool Solve3x3(double[,] a, double[] b, out double[] x)
    {
        // Augmented-matrix Gaussian elimination with partial pivoting; 3x3 is small enough
        // that a general linear-algebra dependency would be overkill.
        var m = new double[3, 4];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
                m[i, j] = a[i, j];
            m[i, 3] = b[i];
        }

        for (var col = 0; col < 3; col++)
        {
            var pivotRow = col;
            var pivotValue = Math.Abs(m[col, col]);
            for (var row = col + 1; row < 3; row++)
            {
                if (Math.Abs(m[row, col]) > pivotValue)
                {
                    pivotValue = Math.Abs(m[row, col]);
                    pivotRow = row;
                }
            }

            if (pivotValue < 1e-14)
            {
                x = Array.Empty<double>();
                return false;
            }

            if (pivotRow != col)
            {
                for (var j = 0; j < 4; j++)
                    (m[col, j], m[pivotRow, j]) = (m[pivotRow, j], m[col, j]);
            }

            for (var row = 0; row < 3; row++)
            {
                if (row == col)
                    continue;
                var factor = m[row, col] / m[col, col];
                for (var j = col; j < 4; j++)
                    m[row, j] -= factor * m[col, j];
            }
        }

        x = new[] { m[0, 3] / m[0, 0], m[1, 3] / m[1, 1], m[2, 3] / m[2, 2] };
        return true;
    }

    private static double Dot(double[] a, double[] b)
    {
        var sum = 0.0;
        for (var i = 0; i < a.Length; i++)
            sum += a[i] * b[i];
        return sum;
    }
}
