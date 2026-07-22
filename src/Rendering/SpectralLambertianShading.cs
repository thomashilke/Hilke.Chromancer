using System;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// GL-free reference implementation of the per-band Lambertian formula
/// <see cref="SpectralShadingPass"/>'s fragment shader evaluates once per pixel: outgoing
/// $L(\lambda) = \dfrac{E(\lambda)\, R(\lambda)}{\pi}\cos\theta$ (irradiance $E$, reflectance $R$), rectangular-quadrature
/// integrated against the CIE 1931 color-matching functions into CIE XYZ (see
/// <see cref="ColorMatchingFunctions.Integrate"/>). Kept independent of any GL type — both
/// so the physics is unit-testable without a graphics context (chromaticity must depend
/// only on the illuminant/reflectance spectra, never on the cosine term or an overall
/// reflectance scale — the feature plan's "Validate on a single Lambertian sphere ...
/// output chromaticity should match the expected value analytically") and so
/// <c>Program</c> can reuse the exact same formula to pick a physically-grounded default
/// exposure for <see cref="SpectralResolvePass"/>.
/// </summary>
public static class SpectralLambertianShading
{
    public static CieXyz Shade(
        SpectralDistribution illuminant,
        SpectralDistribution reflectance,
        double cosineTerm,
        ColorMatchingFunctions cmf
    )
    {
        if (illuminant.Range != reflectance.Range || illuminant.Range != cmf.Range)
            throw new ArgumentException(
                "illuminant, reflectance and cmf must share the same SpectralRange."
            );
        if (cosineTerm < 0.0)
            throw new ArgumentOutOfRangeException(nameof(cosineTerm), "cosineTerm must be >= 0.");

        var outgoingRadiance = illuminant * reflectance * (cosineTerm / Math.PI);
        return cmf.Integrate(outgoingRadiance);
    }
}
