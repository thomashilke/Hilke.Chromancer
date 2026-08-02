using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Per-frame context threaded through every <see cref="IRenderPass"/> in a fixed sequence
/// (e.g. <see cref="View"/>'s four internal stages), in order. Carries the GL API instance,
/// the current framebuffer size, and a small named-output bag so a pass can publish data
/// (e.g. a texture handle) that a later pass in the same frame consumes — without a full
/// render-graph scheduler: passes are just an explicit ordered sequence, and dependencies
/// are "an earlier pass wrote this key before I run."
/// </summary>
public readonly struct RenderPassContext
{
    private readonly Dictionary<string, object> _outputs;

    public GL Gl { get; }
    public int FramebufferWidth { get; }
    public int FramebufferHeight { get; }
    public double DeltaTimeSeconds { get; }

    public RenderPassContext(
        GL gl,
        int framebufferWidth,
        int framebufferHeight,
        double deltaTimeSeconds
    )
        : this(
            gl,
            framebufferWidth,
            framebufferHeight,
            deltaTimeSeconds,
            new Dictionary<string, object>()
        ) { }

    private RenderPassContext(
        GL gl,
        int framebufferWidth,
        int framebufferHeight,
        double deltaTimeSeconds,
        Dictionary<string, object> outputs
    )
    {
        Gl = gl;
        FramebufferWidth = framebufferWidth;
        FramebufferHeight = framebufferHeight;
        DeltaTimeSeconds = deltaTimeSeconds;
        _outputs = outputs;
    }

    /// <summary>Publishes a value under <paramref name="key"/> for later passes in this
    /// same frame to read via <see cref="GetInput{T}"/>/<see cref="TryGetInput{T}"/>.</summary>
    public void SetOutput<T>(string key, T value) => _outputs[key] = value!;

    /// <summary>Reads a value an earlier pass published this frame. Throws
    /// <see cref="KeyNotFoundException"/> if no pass has published <paramref name="key"/>
    /// yet — passes that depend on it must run later in the pipeline's order.</summary>
    public T GetInput<T>(string key)
    {
        if (!_outputs.TryGetValue(key, out var value))
            throw new KeyNotFoundException(
                $"No pass has published output '{key}' yet — check pipeline pass ordering."
            );

        return (T)value;
    }

    public bool TryGetInput<T>(string key, out T value)
    {
        if (_outputs.TryGetValue(key, out var raw) && raw is T typed)
        {
            value = typed;
            return true;
        }

        value = default!;
        return false;
    }
}
