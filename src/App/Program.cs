using System;
using System.Numerics;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using XInput2Input;

public class Program
{
    private static IWindow? _window;
    private static XInput2InputContext? _input;

    public static void Main(string[] args)
    {
        Silk.NET.Windowing.Sdl.SdlWindowing.RegisterPlatform();
        Silk.NET.Windowing.Sdl.SdlWindowing.Use();
        Silk.NET.Input.Sdl.SdlInput.RegisterPlatform();
        Silk.NET.Input.Sdl.SdlInput.Use();

        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(800, 600),
            Title = "My first Silk.NET applicatione"
        };

        _window = Window.Create(options);

        _window.Load += OnLoad;
        _window.Render += OnRender;
        _window.Update += OnUpdate;

        _window.Run();
        Console.WriteLine("Hello");
    }

    private static void OnScroll(IMouse mouse, ScrollWheel scrollWheel)
    {
        Console.WriteLine($"mouse {mouse.Index} scroll {scrollWheel.X}, {scrollWheel.Y}");
    }

    private unsafe static void OnLoad()
    {
        _input = new XInput2InputContext(_window!);


        _window!.Update += (double _) => _input.PollEvents();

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

    private static void OnUpdate(double deltaTime)
    {

    }

    private static void OnRender(double deltaTime)
    {

    }
}
