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

    /// <summary>Allocates/uploads a 2D array image (<c>TextureTarget.Texture2DArray</c>),
    /// binding this texture first. <paramref name="pixels"/> may be null to only allocate
    /// storage. Layer-major layout: all of layer 0, then layer 1, etc.</summary>
    public unsafe void SetImage2DArray(
        int width,
        int height,
        int layers,
        InternalFormat internalFormat,
        PixelFormat format,
        PixelType type,
        void* pixels,
        int level = 0
    )
    {
        ThrowIfDisposed();
        Bind();
        _gl.TexImage3D(
            Target,
            level,
            internalFormat,
            (uint)width,
            (uint)height,
            (uint)layers,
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

    /// <summary>Allocates (but never uploads pixels to -- multisample images have no CPU
    /// upload path) a multisample 2D image. <see cref="Target"/> must be
    /// <see cref="TextureTarget.Texture2DMultisample"/>; used for <see cref="RenderTarget"/>'s
    /// MSAA color/depth attachments, the actual target <see cref="SpectralShadingPass"/>
    /// rasterizes entities into before <see cref="RenderTarget.Resolve"/> box-filters them
    /// down to an ordinary single-sample texture (`texture()` sampling and
    /// <see cref="GenerateMipmaps"/> are both illegal directly on a multisample image).
    /// <paramref name="fixedSampleLocations"/> true keeps every attachment on this texture
    /// using the same per-pixel sample layout -- required so a multisample color and depth
    /// attachment in the same framebuffer resolve consistently.</summary>
    public void SetImage2DMultisample(
        int width,
        int height,
        InternalFormat internalFormat,
        uint samples,
        bool fixedSampleLocations = true
    )
    {
        ThrowIfDisposed();
        if (Target != TextureTarget.Texture2DMultisample)
            throw new InvalidOperationException(
                $"{nameof(SetImage2DMultisample)} requires Target == TextureTarget.Texture2DMultisample."
            );

        Bind();
        _gl.TexImage2DMultisample(
            Target,
            samples,
            internalFormat,
            (uint)width,
            (uint)height,
            fixedSampleLocations
        );
        Width = width;
        Height = height;
    }

    /// <summary>Computes the full mip chain from level 0 via GL's hardware box-filter
    /// downsample (<c>glGenerateMipmap</c>) — <see cref="LuminanceMeteringPass"/>'s cheap
    /// per-frame "average the whole framebuffer" trick: level 0's average color/luminance
    /// ends up at the smallest generated level, avoiding a full-resolution CPU readback.</summary>
    public void GenerateMipmaps()
    {
        ThrowIfDisposed();
        Bind();
        _gl.GenerateMipmap(Target);
    }

    /// <summary>Synchronously reads back the single red-channel float texel of mip
    /// <paramref name="level"/> (e.g. the 1x1 level <see cref="GenerateMipmaps"/> produced)
    /// via <c>glGetTexImage</c>, for a single-channel (<c>PixelFormat.Red</c>) texture. A
    /// GPU-CPU sync stall, but only for one texel — <see cref="LuminanceMeteringPass"/> is
    /// the only caller, once per frame.</summary>
    public unsafe float ReadRedTexel(int level)
    {
        ThrowIfDisposed();
        Bind();
        float texel = default;
        _gl.GetTexImage(Target, level, PixelFormat.Red, PixelType.Float, &texel);
        return texel;
    }

    /// <summary>Binds this texture as a compute-shader image (<c>glBindImageTexture</c>)
    /// at image unit <paramref name="unit"/> -- <see cref="AtmosphereGpuBaker"/>'s
    /// <c>imageStore</c> write target, distinct from <see cref="Bind"/>'s regular sampler
    /// binding (<c>texture()</c> reads). <paramref name="layered"/> defaults to binding the
    /// whole <c>Texture2DArray</c> (every layer addressable via the image's third
    /// coordinate) rather than a single <paramref name="layer"/>.</summary>
    public void BindImage(
        uint unit,
        GLEnum access,
        GLEnum format,
        int level = 0,
        bool layered = true,
        int layer = 0
    )
    {
        ThrowIfDisposed();
        _gl.BindImageTexture(unit, _handle, level, layered, layer, access, format);
    }

    /// <summary>Synchronously reads back every texel of level 0 as float32, layer-major
    /// (<see cref="Width"/>*<see cref="Height"/> floats per layer, then the next layer) --
    /// e.g. <see cref="AtmosphereEnvironmentImage"/> reading a GPU-baked sky-radiance
    /// texture back for its CPU-side CIE XYZ + linear-sRGB HDR bake. A GPU-CPU sync stall,
    /// but a one-time startup readback of a texture this size (unlike
    /// <see cref="ReadRedTexel"/>'s per-frame single-texel readback).</summary>
    public unsafe float[] ReadPixelsR32F(int layers)
    {
        ThrowIfDisposed();
        Bind();
        var pixels = new float[Width * Height * layers];
        fixed (float* p = pixels)
        {
            _gl.GetTexImage(Target, 0, PixelFormat.Red, PixelType.Float, p);
        }
        return pixels;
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
