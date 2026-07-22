namespace Hilke.Chromancer.XInput2Input;

internal static class XIEventMaskHelpers
{
    public const int XI_LASTEVENT = 32;

    public static int XIMaskLen(int eventId)
    {
        return (eventId >> 3) + 1;
    }

    public static void XISetMask(byte[] mask, int eventId)
    {
        mask[eventId >> 3] |= (byte)(1 << (eventId & 7));
    }
}
