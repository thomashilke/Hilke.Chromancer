using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Thin RAII wrapper over an OpenGL buffer object (VBO/EBO/UBO/...). Owns exactly one GL
/// buffer name and deletes it deterministically on <see cref="Dispose"/> rather than
/// relying on the GC/finalizers, which cannot safely call GL from an arbitrary thread.
/// </summary>
public sealed class GLBuffer : IDisposable
{
    private readonly GL _gl;
    private uint _handle;
    private bool _disposed;

    public uint Handle => _handle;
    public BufferTargetARB Target { get; }

    public GLBuffer(GL gl, BufferTargetARB target)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        Target = target;
        _handle = _gl.GenBuffer();
    }

    public void Bind()
    {
        ThrowIfDisposed();
        _gl.BindBuffer(Target, _handle);
    }

    /// <summary>Uploads <paramref name="data"/> as this buffer's entire store, binding it
    /// to <see cref="Target"/> first.</summary>
    public unsafe void SetData<T>(ReadOnlySpan<T> data, BufferUsageARB usage)
        where T : unmanaged
    {
        ThrowIfDisposed();
        Bind();
        fixed (T* ptr = data)
        {
            _gl.BufferData(Target, (nuint)(data.Length * sizeof(T)), ptr, usage);
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(GLBuffer));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _gl.DeleteBuffer(_handle);
        _handle = 0;
        _disposed = true;
    }
}
