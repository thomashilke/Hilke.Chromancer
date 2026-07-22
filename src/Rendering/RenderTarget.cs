using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Bundles a <see cref="GLFramebuffer"/> with the <see cref="GLTexture"/>s it owns — a pass
/// that needs off-screen output (e.g. <see cref="SpectralShadingPass"/> accumulating CIE
/// XYZ before <see cref="SpectralResolvePass"/> resolves it to a display color) constructs
/// and disposes its own, per the "a pass owns its resources" rule. The color attachment is
/// a float texture (<see cref="InternalFormat.Rgb32f"/>): CIE XYZ tristimulus values are
/// unbounded scene-referred radiometric quantities, not [0, 1] display colors, so they
/// cannot round-trip through a fixed-point target. Fixed-size for now — no
/// <c>Resize</c> hook yet, matching the plan's "skeleton" scope for this step.
/// </summary>
public sealed class RenderTarget : IDisposable
{
    private bool _disposed;

    public GLFramebuffer Framebuffer { get; }
    public GLTexture Color { get; }
    public GLTexture Depth { get; }
    public int Width { get; }
    public int Height { get; }

    public RenderTarget(GL gl, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(gl);
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(width),
                "width and height must be positive."
            );

        Width = width;
        Height = height;

        Color = new GLTexture(gl);
        unsafe
        {
            Color.SetImage2D(
                width,
                height,
                InternalFormat.Rgb32f,
                PixelFormat.Rgb,
                PixelType.Float,
                null
            );
        }
        Color.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.Nearest);
        Color.SetParameter(TextureParameterName.TextureMagFilter, (int)GLEnum.Nearest);
        Color.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        Color.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);

        Depth = new GLTexture(gl);
        unsafe
        {
            Depth.SetImage2D(
                width,
                height,
                InternalFormat.DepthComponent24,
                PixelFormat.DepthComponent,
                PixelType.UnsignedInt,
                null
            );
        }
        Depth.SetParameter(TextureParameterName.TextureMinFilter, (int)GLEnum.Nearest);
        Depth.SetParameter(TextureParameterName.TextureMagFilter, (int)GLEnum.Nearest);

        Framebuffer = new GLFramebuffer(gl);
        Framebuffer.AttachColor(0, Color);
        Framebuffer.AttachDepth(Depth);
        Framebuffer.SetDrawBuffers(DrawBufferMode.ColorAttachment0);
        Framebuffer.Validate();
        GLFramebuffer.BindDefault(gl);
    }

    public void Bind() => Framebuffer.Bind();

    public void Dispose()
    {
        if (_disposed)
            return;

        Framebuffer.Dispose();
        Color.Dispose();
        Depth.Dispose();
        _disposed = true;
    }
}
