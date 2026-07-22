using System;
using System.Runtime.InteropServices;

namespace Hilke.Chromancer.XInput2Input;

[StructLayout(LayoutKind.Sequential)]
internal struct XGenericEventCookie
{
    public int type;
    public ulong serial;
    public int sendEvent;
    public IntPtr display;
    public int extension;
    public int evtype;
    public uint cookie;
    public IntPtr data;
}
