using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Thin RAII wrapper over an OpenGL vertex array object. Owns exactly one GL VAO name and
/// deletes it deterministically on <see cref="Dispose"/>. Core-profile GL requires a bound
/// VAO for any draw call even when no vertex attributes are configured (e.g. a fullscreen
/// triangle generated entirely from <c>gl_VertexID</c> in the vertex shader), which is why
/// this exists as its own wrapper alongside <see cref="GLBuffer"/>/<see cref="GLTexture"/>.
/// </summary>
public sealed class GLVertexArray : IDisposable
{
    private readonly GL _gl;
    private uint _handle;
    private bool _disposed;

    public uint Handle => _handle;

    public GLVertexArray(GL gl)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _handle = _gl.GenVertexArray();
    }

    public void Bind()
    {
        ThrowIfDisposed();
        _gl.BindVertexArray(_handle);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(GLVertexArray));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _gl.DeleteVertexArray(_handle);
        _handle = 0;
        _disposed = true;
    }
}
