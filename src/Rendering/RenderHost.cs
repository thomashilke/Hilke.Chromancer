using System;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Owns window creation and OpenGL context setup — the piece that used to live inline in
/// <c>Program.cs</c> — and drives a <see cref="RenderPipeline"/> once per frame. Exposes
/// the underlying <see cref="IWindow"/> so other subsystems that need the native window
/// handle (e.g. <c>XInput2InputContext</c>) can still be built on top of it.
/// </summary>
public sealed class RenderHost : IDisposable
{
    private int _framebufferWidth;
    private int _framebufferHeight;
    private bool _disposed;

    public IWindow Window { get; }
    public RenderPipeline Pipeline { get; }

    /// <summary>The GL API instance. Only valid after <see cref="Loaded"/> has fired
    /// (i.e. after the window's native GL context exists) — <see langword="null"/> before then.</summary>
    public GL? Gl { get; private set; }

    public RenderHost(WindowOptions options, RenderPipeline pipeline)
    {
        Pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));

        Silk.NET.Windowing.Sdl.SdlWindowing.RegisterPlatform();
        Silk.NET.Windowing.Sdl.SdlWindowing.Use();

        Window = Silk.NET.Windowing.Window.Create(options);
        Window.Load += OnLoad;
        Window.Render += OnRender;
        Window.FramebufferResize += OnFramebufferResize;
        Window.Closing += OnClosing;
    }

    /// <summary>Fires once, while the window is about to close but its native GL context
    /// is still alive — the correct place for consumers to release GL-owned resources
    /// (shader programs, meshes, render targets, ...). <see cref="Pipeline"/> is disposed
    /// just before this fires, for the same reason: waiting until after <see cref="Run"/>
    /// returns is too late, since the context is torn down as part of the window's close
    /// sequence and any later GL call throws (Silk.NET's <c>AssertCreated</c>).</summary>
    public event Action? Closing;

    private void OnClosing()
    {
        Pipeline.Dispose();
        Closing?.Invoke();
    }

    /// <summary>Fires once, after the GL context is created and before the first frame —
    /// the right place for consumers to do their own one-time setup that needs
    /// <see cref="Gl"/> or the native window handle.</summary>
    public event Action? Loaded;

    private void OnLoad()
    {
        Gl = Window.CreateOpenGL();
        _framebufferWidth = Window.FramebufferSize.X;
        _framebufferHeight = Window.FramebufferSize.Y;
        Loaded?.Invoke();
    }

    private void OnFramebufferResize(Vector2D<int> size)
    {
        _framebufferWidth = size.X;
        _framebufferHeight = size.Y;
        Gl?.Viewport(0, 0, (uint)size.X, (uint)size.Y);
    }

    private void OnRender(double deltaTimeSeconds)
    {
        if (Gl is null)
            return;

        var context = new RenderPassContext(
            Gl,
            _framebufferWidth,
            _framebufferHeight,
            deltaTimeSeconds
        );
        Pipeline.Execute(context);
    }

    /// <summary>Blocks, running the window's event/frame loop until it is closed.</summary>
    public void Run() => Window.Run();

    public void Dispose()
    {
        if (_disposed)
            return;

        Pipeline.Dispose();
        Gl?.Dispose();
        Window.Dispose();
        _disposed = true;
    }
}
