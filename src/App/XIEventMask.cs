using System;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
internal struct XIEventMask
{
    public int deviceId;
    public int maskLength;
    public IntPtr mask;
}
