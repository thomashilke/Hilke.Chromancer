using System;
using System.Runtime.InteropServices;

namespace Hilke.Chromancer.XInput2Input;

[StructLayout(LayoutKind.Sequential)]
internal struct XIDeviceEvent
{
    public int type;
    public ulong serial;
    public int sendEvent;
    public IntPtr display;
    public int extension;
    public int evtype;
    public ulong time;
    public int deviceId;
    public int sourceId;
    public int detail;
    public IntPtr root;
    public IntPtr @event;
    public IntPtr child;
    public double rootX;
    public double rootY;
    public double eventX;
    public double eventY;
    public int flags;
    //public int buttons;
    //public int valuators;
    //public int mods;
    //public int group;
}
