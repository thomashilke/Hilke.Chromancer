using System;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// A stable indirection to an asset's current value. Consumers keep this handle — not the
/// raw value — so that when the underlying asset is hot-reloaded from disk, every holder
/// observes the new value through the same object instead of holding a now-stale copy.
/// </summary>
public sealed class Handle<T>
{
    private T _value;

    internal Handle(T initial) => _value = initial;

    /// <summary>The asset's current value. Updated in place by reloads.</summary>
    public T Value => _value;

    /// <summary>Raised after a successful reload, with the newly imported value.</summary>
    public event Action<T>? Reloaded;

    internal void SetValue(T value)
    {
        _value = value;
        Reloaded?.Invoke(value);
    }
}
