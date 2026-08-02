using Hilke.Chromancer.Spectral;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// One entity's light-interaction model, already bound to concrete parameter values — the
/// non-generic seam <see cref="SpectralShadingPass"/> draws every <see cref="SceneGeometry"/>
/// through without knowing which material *family* it is or what parameters that family
/// takes. Never implemented directly by a family: <see cref="MaterialInstance{TParameters}"/>
/// is the sole implementation, pairing an <see cref="IMaterialFamily{TParameters}"/> (the
/// shader + the meaning of its parameters — shared across every entity using that family)
/// with one <c>TParameters</c> value (this entity's own instance of that parameter set).
/// See <see cref="IMaterialFamily{TParameters}"/>'s doc comment for the family/instance
/// split and the shading pipeline contract every family's shader must honor.
/// </summary>
public interface IMaterial
{
    /// <summary>The compiled program implementing this material family's light-interaction
    /// model, kept current across hot-reload by whatever <see cref="Hilke.Chromancer.Assets.Handle{T}"/> the
    /// owning family loaded it through.</summary>
    GLShaderProgram Program { get; }

    /// <summary>Uploads this entity's own parameter values to <paramref name="program"/> —
    /// already <see cref="GLShaderProgram.Use"/>'d and already carrying the shared globals
    /// the shading pipeline contract describes (see <see cref="IMaterialFamily{TParameters}"/>).
    /// <paramref name="range"/> is the owning <see cref="Scene.Range"/>; implementations
    /// validate their own spectral parameters share it before uploading, the same way
    /// <see cref="SpectralShadingPass"/> already validates <see cref="DirectionalLight.Illuminant"/>.
    /// </summary>
    void Bind(GLShaderProgram program, SpectralRange range);
}
