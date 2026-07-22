using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// One stage of a <see cref="RenderPipeline"/>. A pass owns whatever GL resources it needs
/// (buffers, textures, shader programs) and is responsible for releasing them via
/// <see cref="IDisposable.Dispose"/>; the pipeline never reaches into a pass's internals.
/// </summary>
public interface IRenderPass : IDisposable
{
    /// <summary>Human-readable name, surfaced in logs/diagnostics — must be stable and
    /// unique within a given pipeline.</summary>
    string Name { get; }

    /// <summary>Runs this pass for the current frame. Reads whatever inputs earlier passes
    /// published on <paramref name="context"/> and may publish its own outputs for later
    /// passes.</summary>
    void Execute(in RenderPassContext context);
}
