using System;
using System.Collections.Generic;
using Silk.NET.Input;

namespace Hilke.Chromancer.XInput2Input;

internal class XInput2Keyboard : IKeyboard
{
    public XInput2Keyboard(int deviceId, string name)
    {
        DeviceId = deviceId;
        Name = name;
    }

    internal void RaiseKeyDown(Key key, int scancode) => KeyDown?.Invoke(this, key, scancode);

    internal void RaiseKeyUp(Key key, int scancode) => KeyUp?.Invoke(this, key, scancode);

    internal void RaiseChar(char c) => KeyChar?.Invoke(this, c);

    public int DeviceId { get; }

    public IReadOnlyList<Key> SupportedKeys => throw new NotImplementedException();

    public string ClipboardText
    {
        get => throw new NotImplementedException();
        set => throw new NotImplementedException();
    }

    public string Name { get; }

    public int Index => throw new NotImplementedException();

    public bool IsConnected => throw new NotImplementedException();

    public event Action<IKeyboard, Key, int>? KeyDown;
    public event Action<IKeyboard, Key, int>? KeyUp;
    public event Action<IKeyboard, char>? KeyChar;

    public void BeginInput()
    {
        throw new NotImplementedException();
    }

    public void EndInput()
    {
        throw new NotImplementedException();
    }

    public bool IsKeyPressed(Key key)
    {
        throw new NotImplementedException();
    }

    public bool IsScancodePressed(int scancode)
    {
        throw new NotImplementedException();
    }
}
