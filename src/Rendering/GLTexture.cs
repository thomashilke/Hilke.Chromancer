using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Thin RAII wrapper over an OpenGL texture object. Owns exactly one GL texture name and
/// deletes it deterministically on <see cref="Dispose"/>.
/// </summary>
public sealed class GLTexture : IDisposable
{
    private readonly GL _gl;
    private uint _handle;
    private bool _disposed;

    public uint Handle => _handle;
    public TextureTarget Target { get; }
    public int Width { get; private set; }
    public int Height { get; private set; }

    public GLTexture(GL gl, TextureTarget target = TextureTarget.Texture2D)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        Target = target;
        _handle = _gl.GenTexture();
    }

    public void Bind(TextureUnit unit = TextureUnit.Texture0)
    {
        ThrowIfDisposed();
        _gl.ActiveTexture(unit);
        _gl.BindTexture(Target, _handle);
    }

    /// <summary>Allocates/uploads a 2D image, binding this texture first.
    /// <paramref name="pixels"/> may be null to only allocate storage.</summary>
    public unsafe void SetImage2D(
        int width,
        int height,
        InternalFormat internalFormat,
        PixelFormat format,
        PixelType type,
        void* pixels,
        int level = 0
    )
    {
        ThrowIfDisposed();
        Bind();
        _gl.TexImage2D(
            Target,
            level,
            internalFormat,
            (uint)width,
            (uint)height,
            0,
            format,
            type,
            pixels
        );
        if (level == 0)
        {
            Width = width;
            Height = height;
        }
    }

    public void SetParameter(TextureParameterName name, int value)
    {
        ThrowIfDisposed();
        Bind();
        _gl.TexParameter(Target, name, value);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(GLTexture));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _gl.DeleteTexture(_handle);
        _handle = 0;
        _disposed = true;
    }
}
