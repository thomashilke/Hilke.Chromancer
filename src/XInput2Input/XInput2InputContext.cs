using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Silk.NET.Input;

namespace Hilke.Chromancer.XInput2Input;

public class XInput2InputContext : IInputContext
{
    private int _xiOpcode;

    private readonly List<IMouse> _mice = new();
    private readonly List<IKeyboard> _keyboards = new();

    private readonly Dictionary<int, XInput2Mouse> _mouseById = new();
    private readonly Dictionary<int, XInput2Keyboard> _keyboardById = new();

    public IntPtr _display { get; private set; }

    public XInput2InputContext(Silk.NET.Windowing.IWindow window)
    {
        _display = Bindings.XOpenDisplay(IntPtr.Zero);

        if (_display == IntPtr.Zero)
        {
            throw new Exception();
        }

        InitializeXInput2();
        InitializeXInputExtension();
        SelectEvents(window);
        EnumerateDevices();
    }

    private void SelectEvents(Silk.NET.Windowing.IWindow window)
    {
        var info = Silk.NET.Windowing.Sdl.SdlWindowing.GetSysWMInfo(window);

        unsafe
        {
            SelectXIEvents((IntPtr)info.Value.Info.X11.Window);
            Bindings.XSelectInput(_display, (IntPtr)info.Value.Info.X11.Window, 1L << 35);
        }
    }

    private unsafe void EnumerateDevices()
    {
        int deviceCount;

        var devicePtr = Bindings.XIQueryDevice(_display, XI.XIAllDevices, out deviceCount);
        var devices = (XIDeviceInfo*)devicePtr;

        for (var i = 0; i < deviceCount; ++i)
        {
            var device = devices[i];

            var name = Marshal.PtrToStringAnsi(device.name) ?? "Unknown";

            switch (device.use)
            {
                case XI.XISlavePointer:
                {
                    var mouse = new XInput2Mouse(device.deviceId, name);

                    _mice.Add(mouse);
                    _mouseById[device.deviceId] = mouse;

                    //Console.WriteLine($"Pointer {name} ({device.deviceId})");
                    break;
                }

                case XI.XISlaveKeyboard:
                {
                    var keyboard = new XInput2Keyboard(device.deviceId, name);

                    _keyboards.Add(keyboard);
                    _keyboardById[device.deviceId] = keyboard;

                    //Console.WriteLine($"Keyboard {name} ({device.deviceId})");
                    break;
                }
            }
        }

        Bindings.XIFreeDeviceInfo(devicePtr);
    }

    private void InitializeXInput2()
    {
        int major = 2;
        int minor = 3;

        var result = Bindings.XIQueryVersion(_display, ref major, ref minor);

        if (result != 0)
        {
            throw new Exception();
        }
    }

    private void InitializeXInputExtension()
    {
        int eventBase;
        int errorBase;

        if (
            Bindings.XQueryExtension(
                _display,
                "XInputExtension",
                out _xiOpcode,
                out eventBase,
                out errorBase
            ) == 0
        )
        {
            throw new Exception();
        }
    }

    public void SelectXIEvents(IntPtr window)
    {
        int len = XIEventMaskHelpers.XIMaskLen(XIEventMaskHelpers.XI_LASTEVENT);
        byte[] mask = new byte[len];

        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_Motion);
        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_ButtonPress);
        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_ButtonRelease);
        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_KeyPress);
        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_KeyRelease);
        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_TouchBegin);
        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_TouchEnd);
        XIEventMaskHelpers.XISetMask(mask, XIEvent.XI_TouchUpdate);

        var maskHandle = GCHandle.Alloc(mask, GCHandleType.Pinned);

        try
        {
            XIEventMask m = new XIEventMask
            {
                deviceId = XI.XIAllDevices,
                maskLength = mask.Length,
                mask = maskHandle.AddrOfPinnedObject(),
            };

            Bindings.XISelectEvents(_display, window, ref m, 1);
        }
        finally
        {
            maskHandle.Free();
        }
    }

    public void PollEvents()
    {
        const int GenericEvent = 35;

        while (Bindings.XPending(_display) > 0)
        {
            Bindings.XNextEvent(_display, out var ev);

            if (ev.type != GenericEvent)
            {
                continue;
            }

            if (ev.xcookie.extension != _xiOpcode)
            {
                continue;
            }

            if (!Bindings.XGetEventData(ev.xcookie.display, ref ev.xcookie))
            {
                continue;
            }

            HandleXIEvent(ref ev.xcookie);

            Bindings.XFreeEventData(_display, ref ev.xcookie);
        }
    }

    private unsafe void HandleXIEvent(ref XGenericEventCookie xcookie)
    {
        switch (xcookie.evtype)
        {
            case XIEvent.XI_Motion:
            case XIEvent.XI_ButtonPress:
            case XIEvent.XI_ButtonRelease:
            case XIEvent.XI_TouchBegin:
            case XIEvent.XI_TouchUpdate:
            case XIEvent.XI_TouchEnd:
            {
                var devEvent = (XIDeviceEvent*)xcookie.data;
                int sourceId = devEvent->sourceId;

                if (_mouseById.TryGetValue(sourceId, out var mouse))
                {
                    HandleMouseEvent(mouse, devEvent);
                }

                break;
            }
            case XIEvent.XI_KeyPress:
            case XIEvent.XI_KeyRelease:
            {
                var devEvent = (XIDeviceEvent*)xcookie.data;
                int sourceId = devEvent->sourceId;

                if (_keyboardById.TryGetValue(sourceId, out var keyboard))
                {
                    HandleKeyboardEvent(keyboard, devEvent);
                }

                break;
            }
        }
    }

    private unsafe void HandleKeyboardEvent(XInput2Keyboard keyboard, XIDeviceEvent* devEvent)
    {
        var key = (Key)devEvent->detail;

        switch (devEvent->evtype)
        {
            case XIEvent.XI_KeyPress:
                keyboard.RaiseKeyDown(key, devEvent->detail);
                break;

            case XIEvent.XI_KeyRelease:
                keyboard.RaiseKeyUp(key, devEvent->detail);
                break;
        }
    }

    private unsafe void HandleMouseEvent(XInput2Mouse mouse, XIDeviceEvent* devEvent)
    {
        mouse.UpdatePosition((float)devEvent->eventX, (float)devEvent->eventY);

        switch (devEvent->evtype)
        {
            case XIEvent.XI_ButtonPress:
                HandleButtonEvent(mouse, devEvent->detail, isPress: true);
                break;

            case XIEvent.XI_ButtonRelease:
                HandleButtonEvent(mouse, devEvent->detail, isPress: false);
                break;
        }
    }

    /// <summary>Routes a raw X11 button number (<see cref="X11Button"/>) to the matching
    /// <see cref="Silk.NET.Input.MouseButton"/> down/up event, or -- for the legacy
    /// scroll-wheel buttons -- to <see cref="XInput2Mouse.RaiseScroll"/> instead. A bare
    /// <c>(MouseButton)detail</c> cast (this method's original implementation) is wrong:
    /// X11's button numbering (Left=1, Middle=2, Right=3) doesn't match Silk.NET's
    /// zero-based enum (Left=0, Right=1, Middle=2), so it silently swapped Left and Right
    /// and left Middle correct only by coincidence -- see <see cref="X11Button"/>'s doc
    /// comment. Scroll only fires on press (the release that immediately follows a wheel
    /// tick carries no separate signal); unmapped buttons (6+) are ignored.</summary>
    private static void HandleButtonEvent(XInput2Mouse mouse, int x11Button, bool isPress)
    {
        switch (x11Button)
        {
            case X11Button.Left:
                RaiseButton(mouse, MouseButton.Left, isPress);
                break;
            case X11Button.Middle:
                RaiseButton(mouse, MouseButton.Middle, isPress);
                break;
            case X11Button.Right:
                RaiseButton(mouse, MouseButton.Right, isPress);
                break;
            case X11Button.ScrollUp:
                if (isPress)
                    mouse.RaiseScroll(0f, 1f);
                break;
            case X11Button.ScrollDown:
                if (isPress)
                    mouse.RaiseScroll(0f, -1f);
                break;
        }
    }

    private static void RaiseButton(XInput2Mouse mouse, MouseButton button, bool isPress)
    {
        if (isPress)
            mouse.RaiseMouseDown(button);
        else
            mouse.RaiseMouseUp(button);
    }

    public nint Handle => throw new NotImplementedException();

    public IReadOnlyList<IGamepad> Gamepads => Array.Empty<IGamepad>();

    public IReadOnlyList<IJoystick> Joysticks => Array.Empty<IJoystick>();

    public IReadOnlyList<IKeyboard> Keyboards => _keyboards;

    public IReadOnlyList<IMouse> Mice => _mice;

    public IReadOnlyList<IInputDevice> OtherDevices => Array.Empty<IInputDevice>();

    public event Action<IInputDevice, bool>? ConnectionChanged;

    public void Dispose()
    {
        if (_display != IntPtr.Zero)
        {
            Bindings.XCloseDisplay(_display);
            _display = IntPtr.Zero;
        }
    }
}
