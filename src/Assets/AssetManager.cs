using System;
using System.Collections.Generic;
using System.IO;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Central registry of hot-reloadable assets, keyed by normalized absolute path. Loading
/// an asset returns a stable <see cref="Handle{T}"/>; file-change notifications (normally
/// forwarded by a <see cref="DirectoryWatcher"/>, but callable directly — that's what makes
/// this class testable without a real filesystem) are debounced and only actually
/// re-imported when <see cref="ProcessPendingReloads"/> is called. That call is
/// deliberately not automatic: reload re-runs importer code (GPU uploads, GL calls, ...)
/// that is only safe on whichever single thread owns those resources, so draining pending
/// reloads is the caller's job (e.g. once per frame on the render thread).
/// </summary>
public sealed class AssetManager
{
    private readonly TimeSpan _debounce;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();
    private readonly Dictionary<string, IAssetEntry> _entries = new();
    private readonly Dictionary<string, DateTimeOffset> _pending = new();

    /// <param name="debounce">Quiet period a path's change must go unmodified for before
    /// it is reloaded. Defaults to 150ms, long enough to coalesce the burst of events most
    /// editors/compilers emit for a single logical save.</param>
    /// <param name="clock">Time source; overridable for deterministic tests.</param>
    public AssetManager(TimeSpan? debounce = null, Func<DateTimeOffset>? clock = null)
    {
        _debounce = debounce ?? TimeSpan.FromMilliseconds(150);
        _now = clock ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Raised after a file change is applied: the asset at this path was
    /// re-imported and its <see cref="Handle{T}"/> updated.</summary>
    public event Action<string>? AssetReloaded;

    /// <summary>Raised when a reload's import threw; the asset keeps its previous value.</summary>
    public event Action<string, Exception>? AssetReloadFailed;

    /// <summary>
    /// Loads the asset at <paramref name="path"/> with <paramref name="importer"/>, or —
    /// if that path is already loaded — returns the existing handle unchanged.
    /// </summary>
    public Handle<T> Load<T>(string path, IAssetImporter<T> importer)
    {
        ArgumentNullException.ThrowIfNull(importer);
        var normalized = NormalizePath(path);

        lock (_lock)
        {
            if (_entries.TryGetValue(normalized, out var existing))
            {
                if (existing is not AssetEntry<T> typed)
                    throw new InvalidOperationException(
                        $"'{normalized}' is already loaded as a different asset type."
                    );

                return typed.Handle;
            }

            var handle = new Handle<T>(importer.Import(normalized));
            _entries[normalized] = new AssetEntry<T>(normalized, importer, handle);
            return handle;
        }
    }

    /// <summary>
    /// Records that the file at <paramref name="path"/> changed on disk. Safe to call from
    /// any thread (e.g. a <see cref="FileSystemWatcher"/> callback). Paths that were never
    /// <see cref="Load{T}"/>ed are ignored. Repeated notifications for the same path within
    /// the debounce window collapse into a single pending reload.
    /// </summary>
    public void NotifyChanged(string path)
    {
        var normalized = NormalizePath(path);

        lock (_lock)
        {
            if (!_entries.ContainsKey(normalized))
                return;

            _pending[normalized] = _now() + _debounce;
        }
    }

    /// <summary>
    /// Applies every pending reload whose debounce window has elapsed. Must be called
    /// periodically (e.g. once per frame) from the single thread that owns the resources
    /// importers produce. Returns the paths that were actually reloaded.
    /// </summary>
    public IReadOnlyList<string> ProcessPendingReloads()
    {
        var now = _now();
        List<(string Path, IAssetEntry Entry)> due;

        lock (_lock)
        {
            var readyPaths = new List<string>();
            foreach (var pair in _pending)
            {
                if (now >= pair.Value)
                    readyPaths.Add(pair.Key);
            }

            due = new List<(string, IAssetEntry)>(readyPaths.Count);
            foreach (var path in readyPaths)
            {
                _pending.Remove(path);
                if (_entries.TryGetValue(path, out var entry))
                    due.Add((path, entry));
            }
        }

        // Reload outside the lock: importers do file I/O (and, later, GL calls), and
        // firing user event handlers while holding an internal lock invites reentrancy
        // deadlocks (e.g. a handler calling back into Load/NotifyChanged).
        var reloaded = new List<string>(due.Count);
        foreach (var (path, entry) in due)
        {
            if (entry.TryReload(out var error))
            {
                reloaded.Add(path);
                AssetReloaded?.Invoke(path);
            }
            else
            {
                AssetReloadFailed?.Invoke(path, error!);
            }
        }

        return reloaded;
    }

    private static string NormalizePath(string path) => Path.GetFullPath(path);

    private interface IAssetEntry
    {
        bool TryReload(out Exception? error);
    }

    private sealed class AssetEntry<T> : IAssetEntry
    {
        private readonly string _path;
        private readonly IAssetImporter<T> _importer;

        public Handle<T> Handle { get; }

        public AssetEntry(string path, IAssetImporter<T> importer, Handle<T> handle)
        {
            _path = path;
            _importer = importer;
            Handle = handle;
        }

        public bool TryReload(out Exception? error)
        {
            try
            {
                Handle.SetValue(_importer.Import(_path));
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex;
                return false;
            }
        }
    }
}
