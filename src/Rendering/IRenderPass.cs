using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// One stage of a frame's render sequence (e.g. <see cref="View"/>'s four fixed internal
/// stages). A pass owns whatever GL resources it needs (buffers, textures, shader
/// programs) and is responsible for releasing them via <see cref="IDisposable.Dispose"/>.
/// </summary>
public interface IRenderPass : IDisposable
{
    /// <summary>Human-readable name, surfaced in logs/diagnostics — must be stable and
    /// unique within whatever sequence of passes this one runs alongside.</summary>
    string Name { get; }

    /// <summary>Runs this pass for the current frame. Reads whatever inputs earlier passes
    /// published on <paramref name="context"/> and may publish its own outputs for later
    /// passes.</summary>
    void Execute(in RenderPassContext context);
}
