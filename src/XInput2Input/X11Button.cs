namespace Hilke.Chromancer.XInput2Input;

/// <summary>Core X11 pointer button numbers (Xlib's <c>Button1</c>..<c>Button5</c>) as
/// reported in <see cref="XIDeviceEvent.detail"/> for <see cref="XIEvent.XI_ButtonPress"/>/
/// <see cref="XIEvent.XI_ButtonRelease"/>. NOT the same numbering as
/// <see cref="Silk.NET.Input.MouseButton"/> (zero-based: Left=0, Right=1, Middle=2, ...) --
/// see <c>XInput2InputContext.HandleButtonEvent</c>, which translates rather than casts
/// directly. <see cref="ScrollUp"/>/<see cref="ScrollDown"/> are the legacy scroll-wheel
/// "buttons" the X server's <c>libinput</c> driver still synthesizes alongside its native
/// smooth-scroll valuator data, for XI 1.x-era client compatibility -- this backend reads
/// only that legacy path (no XIScrollClass valuator decoding), which covers ordinary wheel
/// mice/touchpads but not fractional smooth-scroll deltas.</summary>
internal static class X11Button
{
    public const int Left = 1;
    public const int Middle = 2;
    public const int Right = 3;
    public const int ScrollUp = 4;
    public const int ScrollDown = 5;
}
