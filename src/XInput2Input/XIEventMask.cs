using System;
using System.Runtime.InteropServices;

namespace Hilke.Chromancer.XInput2Input;

[StructLayout(LayoutKind.Sequential)]
internal struct XIEventMask
{
    public int deviceId;
    public int maskLength;
    public IntPtr mask;
}
