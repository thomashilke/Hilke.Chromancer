using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// RAII wrapper over an OpenGL framebuffer object (FBO). Supports one or more color
/// attachments (MRT) via <see cref="AttachColor"/> + <see cref="SetDrawBuffers"/>, plus an
/// optional depth attachment via <see cref="AttachDepth"/>; <see cref="Validate"/> checks
/// <c>glCheckFramebufferStatus</c> and throws on an incomplete target rather than silently
/// producing broken output. Owns exactly one GL framebuffer name and deletes it
/// deterministically on <see cref="Dispose"/> — the attached <see cref="GLTexture"/>s are
/// owned by whoever constructed them (see <see cref="RenderTarget"/>), not by this class.
/// </summary>
public sealed class GLFramebuffer : IDisposable
{
    private readonly GL _gl;
    private uint _handle;
    private bool _disposed;

    public uint Handle => _handle;

    public GLFramebuffer(GL gl)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _handle = _gl.GenFramebuffer();
    }

    public void Bind()
    {
        ThrowIfDisposed();
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _handle);
    }

    /// <summary>Binds the default (window) framebuffer — the target every pass that
    /// renders to the screen (rather than an off-screen <see cref="RenderTarget"/>) must
    /// restore before drawing.</summary>
    public static void BindDefault(GL gl) => gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

    public void AttachColor(uint index, GLTexture texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        Bind();
        _gl.FramebufferTexture2D(
            FramebufferTarget.Framebuffer,
            FramebufferAttachment.ColorAttachment0 + (int)index,
            texture.Target,
            texture.Handle,
            0
        );
    }

    public void AttachDepth(GLTexture texture)
    {
        ArgumentNullException.ThrowIfNull(texture);
        Bind();
        _gl.FramebufferTexture2D(
            FramebufferTarget.Framebuffer,
            FramebufferAttachment.DepthAttachment,
            texture.Target,
            texture.Handle,
            0
        );
    }

    /// <summary>Declares which color attachments the fragment shader writes to, in
    /// <c>layout(location = n)</c> order. Required for more than one color attachment
    /// (MRT); a single attachment defaults to <c>ColorAttachment0</c> without this call.</summary>
    public void SetDrawBuffers(params DrawBufferMode[] buffers)
    {
        Bind();
        _gl.DrawBuffers(buffers);
    }

    /// <summary>Checks the framebuffer is complete, throwing with the GL status enum
    /// otherwise instead of letting rendering silently produce a broken target.</summary>
    public void Validate()
    {
        Bind();
        var status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            throw new InvalidOperationException($"Framebuffer incomplete: {status}");
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(GLFramebuffer));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _gl.DeleteFramebuffer(_handle);
        _handle = 0;
        _disposed = true;
    }
}
