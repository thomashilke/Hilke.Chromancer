using System.Runtime.InteropServices;

namespace Hilke.Chromancer.XInput2Input;

[StructLayout(LayoutKind.Explicit, Size = 192)]
internal unsafe struct XEvent
{
    [FieldOffset(0)]
    public int type;

    [FieldOffset(0)]
    public XGenericEventCookie xcookie;
}
