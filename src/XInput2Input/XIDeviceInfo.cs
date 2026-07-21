using System;
using System.Runtime.InteropServices;

namespace XInput2Input;

[StructLayout(LayoutKind.Sequential)]
internal struct XIDeviceInfo
{
    public int deviceId;
    public IntPtr name;
    public int use;
    public int attachment;
    public int enabled;
    public int numClasses;
    public IntPtr classes;
}
