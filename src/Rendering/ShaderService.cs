using System;
using System.Collections.Generic;
using System.IO;
using Hilke.Chromancer.Assets;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// <see cref="IShaderService"/> built on <see cref="AssetManager"/>: resolves shader paths
/// relative to a single shaders directory, watches that directory for changes via a
/// <see cref="DirectoryWatcher"/> it owns, and disposes each shader's superseded
/// <see cref="GLShaderProgram"/> automatically on reload — the bookkeeping every call site
/// used to repeat by hand (a <c>handle.Reloaded += program => ...</c> closure per shader).
/// Caches by relative path so repeated <see cref="Load"/> calls for the same
/// shader (e.g. two passes sharing one program) return the same handle instead of wiring
/// duplicate reload/dispose subscriptions.
/// </summary>
public sealed class ShaderService : IShaderService, IDisposable
{
    private readonly GL _gl;
    private readonly AssetManager _assets;
    private readonly string _shadersDirectory;
    private readonly DirectoryWatcher _watcher;
    private readonly Dictionary<string, Handle<GLShaderProgram>> _handles = new();
    private bool _disposed;

    public ShaderService(GL gl, AssetManager assets, string shadersDirectory)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _assets = assets ?? throw new ArgumentNullException(nameof(assets));
        _shadersDirectory =
            shadersDirectory ?? throw new ArgumentNullException(nameof(shadersDirectory));
        _watcher = new DirectoryWatcher(_assets, _shadersDirectory);
    }

    public Handle<GLShaderProgram> Load(string relativePath)
    {
        if (_handles.TryGetValue(relativePath, out var cached))
            return cached;

        var absolutePath = Path.Combine(_shadersDirectory, relativePath);
        var handle = _assets.Load(absolutePath, new ShaderAssetImporter(_gl));

        var previous = handle.Value;
        handle.Reloaded += program =>
        {
            previous.Dispose();
            previous = program;
        };

        _handles[relativePath] = handle;
        return handle;
    }

    /// <summary>Stops watching the shaders directory and disposes every loaded shader's
    /// current <see cref="GLShaderProgram"/>. Must run while the GL context is still
    /// alive — call from <see cref="RenderHost.Closing"/>, not after
    /// <see cref="RenderHost.Run"/> returns: by then the native context is already torn
    /// down and any GL delete call throws.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _watcher.Dispose();
        foreach (var handle in _handles.Values)
            handle.Value.Dispose();

        _disposed = true;
    }
}
