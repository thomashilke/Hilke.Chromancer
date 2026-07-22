using System;
using System.Runtime.InteropServices;

namespace Hilke.Chromancer.XInput2Input;

internal static class Bindings
{
    private const string X11 = "libX11";
    private const string XI = "libXi";

    [DllImport(X11)]
    public static extern IntPtr XOpenDisplay(IntPtr display);

    [DllImport(X11)]
    public static extern IntPtr XCloseDisplay(IntPtr display);

    [DllImport(X11)]
    public static extern IntPtr XDefaultScreen(IntPtr display);

    [DllImport(X11)]
    public static extern IntPtr XRootWindow(IntPtr display, int screen);

    [DllImport(X11)]
    internal static extern int XNextEvent(IntPtr display, out XEvent xevent);

    [DllImport(X11)]
    public static extern int XPending(IntPtr display);

    [DllImport(X11)]
    internal static extern bool XGetEventData(IntPtr display, ref XGenericEventCookie cookie);

    [DllImport(X11)]
    internal static extern void XFreeEventData(IntPtr display, ref XGenericEventCookie cookie);

    [DllImport(X11)]
    public static extern int XQueryExtension(
        IntPtr display,
        string name,
        out int opcode,
        out int eventBase,
        out int errorBase
    );

    [DllImport(X11)]
    public static extern int XSelectInput(IntPtr display, IntPtr window, long eventMask);

    [DllImport(XI)]
    public static extern IntPtr XIQueryVersion(IntPtr display, ref int major, ref int minor);

    [DllImport(XI)]
    public static extern IntPtr XIQueryDevice(IntPtr display, int deviceId, out int ndevices);

    [DllImport(XI)]
    public static extern IntPtr XIFreeDeviceInfo(IntPtr info);

    [DllImport(XI)]
    internal static extern int XISelectEvents(
        IntPtr display,
        IntPtr window,
        ref XIEventMask masks,
        int numMasks
    );
}
