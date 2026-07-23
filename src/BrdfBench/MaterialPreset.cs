using System;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.BrdfBench;

/// <summary>
/// One bulk-metal comparison target: a MERL BRDF database file name and, when this codebase
/// has real n(lambda)/k(lambda) data for it, a <see cref="ComplexIor"/> source. <see
/// cref="Ior"/> is <c>null</c> for materials with no clean single-element/alloy literature
/// source — those get the RGB-upsampled-base-color comparison only (see
/// <see cref="HemisphericalReflectance"/>/<see cref="ReflectanceRgb"/>).
/// </summary>
public readonly record struct MaterialPreset(
    string Name,
    string MerlFileName,
    Func<SpectralRange, ComplexIor>? Ior
);

/// <summary>
/// The 9 MERL database samples classified as clean bulk/alloy metals fitting the
/// glTF-style metallic-roughness model (metallic=1, opaque, undamaged, uncoated conductor
/// surface) — every metallic-paint, surface-treated (oxidized/greased), and non-metal
/// (ceramic/mineral) sample is excluded. 5 have real IOR data (<see cref="MaterialPreset.Ior"/>
/// non-null); the remaining 4 (alloys with no clean single-element literature source) fall
/// back to an RGB-upsampled base color only.
/// </summary>
public static class MaterialPresets
{
    public static readonly MaterialPreset[] All =
    {
        new("Aluminium", "aluminium.binary", MeasuredIorPresets.Aluminium),
        new("Brass", "brass.binary", null),
        new("Chromium", "chrome.binary", MeasuredIorPresets.Chromium),
        new("ChromeSteel", "chrome-steel.binary", r => MeasuredIorPresets.HighSpeedSteel(r)),
        new("Nickel", "nickel.binary", MeasuredIorPresets.Nickel),
        new("Ss440", "ss440.binary", null),
        new("Steel", "steel.binary", null),
        new(
            "TungstenCarbide",
            "tungsten-carbide.binary",
            r => MeasuredIorPresets.TungstenCarbide(r)
        ),
        new("AlumBronze", "alum-bronze.binary", null),
    };
}
