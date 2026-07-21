using System;
using System.IO;
using System.Numerics;
using Assets;
using Rendering;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using XInput2Input;

public class Program
{
    private static RenderHost? _renderHost;
    private static XInput2InputContext? _input;
    private static AssetManager? _assets;
    private static DirectoryWatcher? _shaderWatcher;
    private static Handle<GLShaderProgram>? _shaderHandle;

    public static void Main(string[] args)
    {
        Silk.NET.Input.Sdl.SdlInput.RegisterPlatform();
        Silk.NET.Input.Sdl.SdlInput.Use();

        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(800, 600),
            Title = "My first Silk.NET applicatione",
        };

        var pipeline = new RenderPipeline(
            new IRenderPass[] { new ClearScreenPass(new Vector4(0.1f, 0.1f, 0.15f, 1f)) }
        );

        _renderHost = new RenderHost(options, pipeline);
        _renderHost.Loaded += OnLoad;

        _renderHost.Run();

        _shaderWatcher?.Dispose();
        _shaderHandle?.Value.Dispose();
        _renderHost.Dispose();
        Console.WriteLine("Hello");
    }

    private static void OnScroll(IMouse mouse, ScrollWheel scrollWheel)
    {
        Console.WriteLine($"mouse {mouse.Index} scroll {scrollWheel.X}, {scrollWheel.Y}");
    }

    private static void OnLoad()
    {
        var gl = _renderHost!.Gl!;

        _assets = new AssetManager();
        _assets.AssetReloaded += path => Console.WriteLine($"[hot-reload] reloaded: {path}");
        _assets.AssetReloadFailed += (path, ex) =>
            Console.WriteLine($"[hot-reload] FAILED to reload {path}:\n{ex.Message}");

        var shadersDir = Path.Combine(FindRepoRoot(), "assets", "shaders");
        var shaderPath = Path.Combine(shadersDir, "fullscreen.glsl");
        _shaderHandle = _assets.Load(shaderPath, new ShaderAssetImporter(gl));

        // The handle only carries the *current* program; the previous one isn't disposed
        // automatically on swap (Assets has no GL knowledge), so track and dispose it here,
        // where the GL context this program belongs to is actually known.
        var previousProgram = _shaderHandle.Value;
        _shaderHandle.Reloaded += program =>
        {
            previousProgram.Dispose();
            previousProgram = program;
        };

        _shaderWatcher = new DirectoryWatcher(_assets, shadersDir);
        _renderHost.Pipeline.AddPass(new ShaderTrianglePass(gl, () => _shaderHandle!.Value));

        _input = new XInput2InputContext(_renderHost!.Window);

        _renderHost.Window.Update += (double _) =>
        {
            _assets.ProcessPendingReloads();
            _input.PollEvents();
        };

        foreach (var dev in _input.Mice)
        {
            dev.Scroll += OnScroll;
            dev.MouseDown += OnMouseDown;
            dev.MouseMove += OnMouseMove;

            Console.WriteLine(dev.Name);
        }

        foreach (var dev in _input.Keyboards)
        {
            dev.KeyDown += OnKeyDown;
            Console.WriteLine(dev.Name);
        }
    }

    /// <summary>Walks up from the running assembly's directory to find the repo root
    /// (identified by <c>TestSDL.slnx</c>), so asset paths resolve the same whether the app
    /// is launched via <c>dotnet run</c> or the built executable directly.</summary>
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TestSDL.slnx")))
            dir = dir.Parent;

        return dir?.FullName
            ?? throw new InvalidOperationException(
                "Could not locate repo root (TestSDL.slnx not found in any parent directory)."
            );
    }

    private static void OnMouseMove(IMouse mouse, Vector2 vector)
    {
        Console.WriteLine($"Mouse {mouse.Name} moved to {mouse.Position.X}, {mouse.Position.Y}");
    }

    private static void OnMouseDown(IMouse mouse, MouseButton button)
    {
        Console.WriteLine($"Mouse {mouse.Name} down at {mouse.Position.X}, {mouse.Position.Y}");
    }

    private static void OnKeyDown(IKeyboard keyboard, Key key, int arg3)
    {
        Console.WriteLine($"Key down: {key}, {arg3}");
    }
}
