using System;
using System.Numerics;
using Rendering;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using XInput2Input;

public class Program
{
    private static RenderHost? _renderHost;
    private static XInput2InputContext? _input;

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
        _renderHost.Dispose();
        Console.WriteLine("Hello");
    }

    private static void OnScroll(IMouse mouse, ScrollWheel scrollWheel)
    {
        Console.WriteLine($"mouse {mouse.Index} scroll {scrollWheel.X}, {scrollWheel.Y}");
    }

    private static void OnLoad()
    {
        _input = new XInput2InputContext(_renderHost!.Window);

        _renderHost.Window.Update += (double _) => _input.PollEvents();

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
