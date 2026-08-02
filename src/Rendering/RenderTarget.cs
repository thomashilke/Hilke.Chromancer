using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Bundles a <see cref="GLFramebuffer"/> with the <see cref="GLTexture"/>s it owns — a pass
/// that needs off-screen output (e.g. <see cref="SpectralShadingPass"/> accumulating CIE
/// XYZ before <see cref="CameraOpticsPass"/>/<see cref="SensorPass"/> resolve it to a display color) constructs
/// and disposes its own, per the "a pass owns its resources" rule. The color attachment is
/// a float texture (<see cref="InternalFormat.Rgb32f"/>): CIE XYZ tristimulus values are
/// unbounded scene-referred radiometric quantities, not [0, 1] display colors, so they
/// cannot round-trip through a fixed-point target. Fixed-size for now — no
/// <c>Resize</c> hook yet, matching the plan's "skeleton" scope for this step.
///
/// Entities are actually rasterized into a second, multisample framebuffer
/// (<see cref="Bind"/>) so triangle silhouettes get real MSAA coverage instead of a single
/// sample per pixel; <see cref="Resolve"/> then box-filters that multisample color+depth
/// down into <see cref="Color"/>/<see cref="Depth"/> via <c>glBlitFramebuffer</c>. Every
/// downstream consumer (<see cref="LuminanceMeteringPass"/>'s mipmap luminance average,
/// <see cref="CameraOpticsPass"/>'s radially-warped per-band dispersion taps) keeps
/// reading <see cref="Color"/> exactly as before — neither `texture()` sampling nor
/// <see cref="GLTexture.GenerateMipmaps"/> is legal directly on a multisample image, so a
/// resolve step is mandatory, not optional, and <see cref="Color"/>/<see cref="Depth"/>
/// stay the single-sample textures those passes were already written against.
/// </summary>
public sealed class RenderTarget : IDisposable
{
    /// <summary>Fixed per this repo's "fixed N, not general" prototype convention (see
    /// <see cref="SpectralShadingPass.MaxLights"/>'s doc comment) — 4x is the long-standing
    /// sweet spot for edge antialiasing (visually close to 8x/16x at a quarter the
    /// sample/bandwidth cost). Clamped in the constructor to whatever the driver actually
    /// supports for these specific formats.</summary>
    public const int DefaultSampleCount = 4;

    private bool _disposed;

    private readonly GLFramebuffer _msaaFramebuffer;
    private readonly GLTexture _msaaColor;
    private readonly GLTexture _msaaDepth;

    /// <summary>The single-sample resolve target — what every pass other than
    /// <see cref="SpectralShadingPass"/> itself actually binds/reads.</summary>
    public GLFramebuffer Framebuffer { get; }
    public GLTexture Color { get; }
    public GLTexture Depth { get; }
    public int Width { get; }
    public int Height { get; }

    /// <summary>The actual sample count in use, after clamping the requested value to
    /// <c>GL_MAX_COLOR_TEXTURE_SAMPLES</c>/<c>GL_MAX_DEPTH_TEXTURE_SAMPLES</c> — those exist
    /// precisely because a driver may support fewer samples for some internal formats than
    /// the generic <c>GL_MAX_SAMPLES</c> would suggest.</summary>
    public int SampleCount { get; }

    public RenderTarget(GL gl, int width, int height, int sampleCount = DefaultSampleCount)
    {
        ArgumentNullException.ThrowIfNull(gl);
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(width),
                "width and height must be positive."
            );
        if (sampleCount < 1)
            throw new ArgumentOutOfRangeException(
                nameof(sampleCount),
                "sampleCount must be at least 1."
            );

        Width = width;
        Height = height;

        // Single-sample resolve target -- format/filtering unchanged from before MSAA.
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
        Depth.SetParameter(TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        Depth.SetParameter(TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);

        Framebuffer = new GLFramebuffer(gl);
        Framebuffer.AttachColor(0, Color);
        Framebuffer.AttachDepth(Depth);
        Framebuffer.SetDrawBuffers(DrawBufferMode.ColorAttachment0);
        Framebuffer.Validate();

        var maxColorSamples = gl.GetInteger(GetPName.MaxColorTextureSamples);
        var maxDepthSamples = gl.GetInteger(GetPName.MaxDepthTextureSamples);
        SampleCount = Math.Clamp(
            sampleCount,
            1,
            Math.Max(1, Math.Min(maxColorSamples, maxDepthSamples))
        );

        // The actual draw target: SpectralShadingPass rasterizes entities in here so
        // triangle edges get real multisample coverage; Resolve() below blits the box-
        // filtered result into Color/Depth once per frame, after drawing and before any
        // pass reads them. No filter/wrap parameters -- neither is meaningful on a
        // multisample image (it is never sampled directly, only blitted).
        _msaaColor = new GLTexture(gl, TextureTarget.Texture2DMultisample);
        _msaaColor.SetImage2DMultisample(width, height, InternalFormat.Rgb32f, (uint)SampleCount);

        _msaaDepth = new GLTexture(gl, TextureTarget.Texture2DMultisample);
        _msaaDepth.SetImage2DMultisample(
            width,
            height,
            InternalFormat.DepthComponent24,
            (uint)SampleCount
        );

        _msaaFramebuffer = new GLFramebuffer(gl);
        _msaaFramebuffer.AttachColor(0, _msaaColor);
        _msaaFramebuffer.AttachDepth(_msaaDepth);
        _msaaFramebuffer.SetDrawBuffers(DrawBufferMode.ColorAttachment0);
        _msaaFramebuffer.Validate();

        GLFramebuffer.BindDefault(gl);
    }

    /// <summary>Binds the multisample framebuffer — the target <see cref="SpectralShadingPass"/>
    /// actually rasterizes entities into every frame. Call <see cref="Resolve"/> after
    /// drawing and before anything reads <see cref="Color"/>/<see cref="Depth"/>.</summary>
    public void Bind() => _msaaFramebuffer.Bind();

    /// <summary>Box-filters the multisample color+depth attachments down into the
    /// single-sample <see cref="Color"/>/<see cref="Depth"/> textures via
    /// <c>glBlitFramebuffer</c>. Must run once per frame after every draw call into
    /// <see cref="Bind"/>'s framebuffer and before any pass reads <see cref="Color"/>
    /// (auto-exposure metering, the final spectral resolve pass).</summary>
    public void Resolve() =>
        _msaaFramebuffer.ResolveTo(
            Framebuffer,
            Width,
            Height,
            ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit
        );

    public void Dispose()
    {
        if (_disposed)
            return;

        _msaaFramebuffer.Dispose();
        _msaaColor.Dispose();
        _msaaDepth.Dispose();
        Framebuffer.Dispose();
        Color.Dispose();
        Depth.Dispose();
        _disposed = true;
    }
}
