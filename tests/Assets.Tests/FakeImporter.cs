using System;
using Hilke.Chromancer.Assets;

namespace Hilke.Chromancer.Assets.Tests;

/// <summary>
/// A deterministic <see cref="IAssetImporter{T}"/> test double: no disk I/O, no timing —
/// the caller controls exactly what each successive <see cref="Import"/> call returns (or
/// throws), and how many times it was called.
/// </summary>
internal sealed class FakeImporter<T> : IAssetImporter<T>
{
    private readonly Func<string, T> _import;

    public int ImportCount { get; private set; }
    public string? LastPath { get; private set; }

    public FakeImporter(Func<string, T> import) => _import = import;

    public static FakeImporter<T> Returning(T value) => new(_ => value);

    public T Import(string absolutePath)
    {
        ImportCount++;
        LastPath = absolutePath;
        return _import(absolutePath);
    }
}
