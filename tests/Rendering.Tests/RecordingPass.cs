using System;
using Hilke.Chromancer.Rendering;

namespace Hilke.Chromancer.Rendering.Tests;

/// <summary>
/// A GL-free <see cref="IRenderPass"/> test double: records when it was executed and
/// disposed, and lets the test inject arbitrary behavior against the
/// <see cref="RenderPassContext"/> (e.g. publishing/reading outputs) without ever touching
/// a real GL instance.
/// </summary>
internal sealed class RecordingPass : IRenderPass
{
    private readonly Action<RenderPassContext>? _onExecute;

    public RecordingPass(string name, Action<RenderPassContext>? onExecute = null)
    {
        Name = name;
        _onExecute = onExecute;
    }

    public string Name { get; }
    public int ExecuteCount { get; private set; }
    public int DisposeCount { get; private set; }

    public void Execute(in RenderPassContext context)
    {
        ExecuteCount++;
        _onExecute?.Invoke(context);
    }

    public void Dispose() => DisposeCount++;
}
