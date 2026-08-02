using System;
using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// One <see cref="SceneGeometry"/>'s instance of a material family's parameter set — pairs a
/// shared <see cref="IMaterialFamily{TParameters}"/> (the shader + the meaning of
/// <typeparamref name="TParameters"/>) with one concrete <see cref="Parameters"/> value
/// (this entity's own reflectance, base color, roughness, ...). Reusable across every
/// family: a family only has to implement <see cref="IMaterialFamily{TParameters}"/> and
/// declare its own <typeparamref name="TParameters"/> type, not write its own
/// <see cref="IMaterial"/> boilerplate. <see cref="SceneGeometry.Material"/> holds this typed
/// as the non-generic <see cref="IMaterial"/> — the seam <see cref="SpectralShadingPass"/>
/// draws every entity through regardless of family — so mutating <see cref="Parameters"/>
/// after construction requires holding a reference typed as the concrete
/// <see cref="MaterialInstance{TParameters}"/>, not going through <see cref="SceneGeometry.Material"/>.
/// </summary>
public sealed class MaterialInstance<TParameters> : IMaterial
{
    private readonly IMaterialFamily<TParameters> _family;

    /// <summary>This entity's own values for its material family's parameter set.</summary>
    public TParameters Parameters { get; set; }

    public MaterialInstance(IMaterialFamily<TParameters> family, TParameters parameters)
    {
        _family = family ?? throw new ArgumentNullException(nameof(family));
        Parameters = parameters;
    }

    public GLShaderProgram Program => _family.Program;

    public void Bind(GLShaderProgram program, SpectralRange range) =>
        _family.BindParameters(program, range, Parameters);
}
