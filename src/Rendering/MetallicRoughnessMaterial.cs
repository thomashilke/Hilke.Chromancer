using System;
using Hilke.Chromancer.Assets;
using Hilke.Chromancer.Materials;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// The metallic-roughness material family (glTF 2.0-style workflow) — paired with
/// <c>assets/shaders/metallic_roughness.glsl</c>, the dedicated fragment shader that
/// implements the actual Cook-Torrance GGX + Schlick-Fresnel BRDF, plus its optional Kulla
/// &amp; Conty 2017 multi-scatter energy-compensation lobe (see
/// <see cref="SpectralMetallicRoughnessShading"/> for the GL-free reference it mirrors,
/// and <see cref="Hilke.Chromancer.Materials.MicrofacetDistribution.Ess"/> for the
/// compensation table <see cref="BindParameters"/> uploads, including when enabling that
/// compensation is and is not appropriate).
/// Loads (and hot-reload-tracks) that shader itself via <see cref="IShaderService"/> at
/// construction, same as <see cref="LambertianMaterial"/> — see that type and
/// <see cref="IMaterialFamily{TParameters}"/> for the family/instance split this
/// implements and the shading pipeline contract this family's shader honors.
///
/// Owning a real <see cref="GLShaderProgram"/> makes this GL-bound — no automated test
/// exists for it; verify by running the app (see <c>AGENTS.md</c>'s Testing &amp; QA
/// section). <c>Hilke.Chromancer.Rendering.Tests.FakeMaterial</c> stands in for tests that only need *some*
/// <see cref="IMaterial"/> on an entity.
/// </summary>
public sealed class MetallicRoughnessMaterial
    : IMaterialFamily<MetallicRoughnessMaterial.Parameters>
{
    /// <summary>One entity's instance of the metallic-roughness family's parameter set:
    /// a per-band base color (used as diffuse albedo when dielectric and as specular F0
    /// when metallic), a metalness scalar (0 = dielectric, 1 = metal), a perceptual
    /// roughness scalar (alpha = roughness^2, per <see cref="Hilke.Chromancer.Materials.MicrofacetBrdf"/>'s
    /// remap), and whether the Kulla &amp; Conty multi-scatter energy-compensation lobe is
    /// enabled (off by default — see <see cref="Hilke.Chromancer.Materials.MicrofacetBrdf"/>'s
    /// remarks on when it is and is not a good fit).</summary>
    public readonly record struct Parameters(
        SpectralDistribution BaseColor,
        double Metallic,
        double Roughness,
        bool MultiScatterCompensation = false
    );

    private const string ShaderRelativePath = "metallic_roughness.glsl";

    private readonly Handle<GLShaderProgram> _programHandle;

    public MetallicRoughnessMaterial(IShaderService shaders)
    {
        ArgumentNullException.ThrowIfNull(shaders);
        _programHandle = shaders.Load(ShaderRelativePath);
    }

    public GLShaderProgram Program => _programHandle.Value;

    public void BindParameters(
        GLShaderProgram program,
        SpectralRange range,
        in Parameters parameters
    )
    {
        if (parameters.BaseColor.Range != range)
            throw new InvalidOperationException(
                "MetallicRoughnessMaterial.Parameters.BaseColor must share the owning Scene's SpectralRange."
            );

        program.SetUniform("uBaseColor", parameters.BaseColor);
        program.SetUniform("uMetallic", (float)parameters.Metallic);
        program.SetUniform("uRoughness", (float)parameters.Roughness);
        program.SetUniform("uMultiScatterCompensation", parameters.MultiScatterCompensation);

        // Multi-scatter energy-compensation table: constant across every entity (depends
        // only on the universal GGX model, not this instance's parameters) but re-uploaded
        // here rather than once at construction, since a shader hot-reload swaps the
        // underlying GLShaderProgram out from under this Handle -- see the type doc
        // comment. Uploaded unconditionally (cheap, precomputed once per process) even
        // when MultiScatterCompensation is off, so toggling it per-draw-call needs no
        // extra upload.
        program.SetUniform("uGgxEssTable", MicrofacetDistribution.GgxEssTableF32);
        program.SetUniform("uGgxEavgTable", MicrofacetDistribution.GgxEavgTableF32);
    }
}
