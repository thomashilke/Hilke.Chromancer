using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.Input;

namespace Hilke.Chromancer.XInput2Input;

internal class XInput2Mouse : IMouse
{
    public XInput2Mouse(int deviceId, string name)
    {
        DeviceId = deviceId;
        Name = name;
    }

    internal void UpdatePosition(float x, float y)
    {
        Position = new Vector2(x, y);
        MouseMove?.Invoke(this, Position);
    }

    internal void RaiseMouseDown(MouseButton button) => MouseDown?.Invoke(this, button);

    internal void RaiseMouseUp(MouseButton button) => MouseUp?.Invoke(this, button);

    internal void RaiseScroll(float x, float y) => Scroll?.Invoke(this, new ScrollWheel(x, y));

    public int DeviceId { get; }

    public IReadOnlyList<MouseButton> SupportedButtons => throw new NotImplementedException();

    public IReadOnlyList<ScrollWheel> ScrollWheels => throw new NotImplementedException();

    public Vector2 Position { get; set; }

    public ICursor Cursor => throw new NotImplementedException();

    public int DoubleClickTime
    {
        get => throw new NotImplementedException();
        set => throw new NotImplementedException();
    }
    public int DoubleClickRange
    {
        get => throw new NotImplementedException();
        set => throw new NotImplementedException();
    }

    public string Name { get; }

    public int Index => throw new NotImplementedException();

    public bool IsConnected => true;

    public event Action<IMouse, MouseButton> MouseDown;
    public event Action<IMouse, MouseButton> MouseUp;
    public event Action<IMouse, MouseButton, Vector2> Click;
    public event Action<IMouse, MouseButton, Vector2> DoubleClick;
    public event Action<IMouse, Vector2> MouseMove;
    public event Action<IMouse, ScrollWheel> Scroll;

    public bool IsButtonPressed(MouseButton btn)
    {
        throw new NotImplementedException();
    }
}
