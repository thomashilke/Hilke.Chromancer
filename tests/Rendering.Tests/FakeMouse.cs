using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.Input;

namespace Hilke.Chromancer.Rendering.Tests;

/// <summary>
/// A minimal <see cref="IMouse"/> test double for <c>TurntableCameraControllerTests</c> --
/// mirrors <c>Hilke.Chromancer.XInput2Input.XInput2Mouse</c>'s shape (only <see
/// cref="DeviceId"/>/<see cref="Position"/> hold real values; everything <see
/// cref="TurntableCameraController"/> never touches throws, same as that real
/// implementation) rather than pulling in a mocking framework this repo doesn't otherwise
/// use.
/// </summary>
internal sealed class FakeMouse : IMouse
{
    public FakeMouse(int deviceId, Vector2 position = default)
    {
        DeviceId = deviceId;
        Position = position;
    }

    public int DeviceId { get; }

    public Vector2 Position { get; set; }

    public IReadOnlyList<MouseButton> SupportedButtons => throw new NotImplementedException();

    public IReadOnlyList<ScrollWheel> ScrollWheels => throw new NotImplementedException();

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

    public string Name => throw new NotImplementedException();

    public int Index => throw new NotImplementedException();

    public bool IsConnected => true;

    public event Action<IMouse, MouseButton>? MouseDown;
    public event Action<IMouse, MouseButton>? MouseUp;
    public event Action<IMouse, MouseButton, Vector2>? Click;
    public event Action<IMouse, MouseButton, Vector2>? DoubleClick;
    public event Action<IMouse, Vector2>? MouseMove;
    public event Action<IMouse, ScrollWheel>? Scroll;

    public bool IsButtonPressed(MouseButton btn) => throw new NotImplementedException();
}
