using System;
using System.Collections.Generic;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// An explicit, ordered list of <see cref="IRenderPass"/>es executed in sequence each
/// frame. Deliberately not a general-purpose render-graph scheduler — pass order *is* the
/// dependency graph, and each pass declares what it needs via
/// <see cref="RenderPassContext.GetInput{T}"/>. Revisit only if the pass count/dependency
/// shape actually outgrows a flat list.
/// </summary>
public sealed class RenderPipeline : IDisposable
{
    private readonly List<IRenderPass> _passes;
    private bool _disposed;

    public RenderPipeline(IEnumerable<IRenderPass> passes) =>
        _passes = new List<IRenderPass>(passes);

    public IReadOnlyList<IRenderPass> Passes => _passes;

    /// <summary>Appends a pass to the end of the pipeline. Intended for passes that need
    /// resources (e.g. GL objects) only available after <see cref="RenderHost.Loaded"/> has
    /// fired — call it from a <see cref="RenderHost.Loaded"/> handler, before the first
    /// <see cref="Execute"/>; pass order is fixed once frames start executing.</summary>
    public void AddPass(IRenderPass pass) =>
        _passes.Add(pass ?? throw new ArgumentNullException(nameof(pass)));

    /// <summary>Runs every pass, in order, against <paramref name="context"/>.</summary>
    public void Execute(in RenderPassContext context)
    {
        foreach (var pass in _passes)
            pass.Execute(context);
    }

    /// <summary>Disposes every pass in reverse execution order (mirrors typical RAII
    /// teardown: last-acquired, first-released).</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        for (var i = _passes.Count - 1; i >= 0; i--)
            _passes[i].Dispose();

        _disposed = true;
    }
}
