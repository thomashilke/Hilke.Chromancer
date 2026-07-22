using System;
using System.IO;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Watches a directory tree for file changes and forwards them to an
/// <see cref="AssetManager"/>. This is the only piece of the asset pipeline that talks to
/// the real filesystem; <see cref="AssetManager"/> itself only ever sees
/// <see cref="AssetManager.NotifyChanged"/> calls, which is what keeps the debounce/reload
/// logic deterministically unit-testable without a real <see cref="FileSystemWatcher"/>.
/// </summary>
public sealed class DirectoryWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly AssetManager _manager;

    public DirectoryWatcher(AssetManager manager, string rootDirectory)
    {
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));

        var fullRoot = Path.GetFullPath(rootDirectory);
        _watcher = new FileSystemWatcher(fullRoot)
        {
            IncludeSubdirectories = true,
            NotifyFilter =
                NotifyFilters.LastWrite
                | NotifyFilters.FileName
                | NotifyFilters.CreationTime
                | NotifyFilters.Size,
        };

        _watcher.Changed += OnChanged;
        _watcher.Created += OnChanged;
        _watcher.Renamed += OnRenamed;
        _watcher.EnableRaisingEvents = true;
    }

    private void OnChanged(object? sender, FileSystemEventArgs e) =>
        _manager.NotifyChanged(e.FullPath);

    private void OnRenamed(object? sender, RenamedEventArgs e) =>
        _manager.NotifyChanged(e.FullPath);

    public void Dispose() => _watcher.Dispose();
}
