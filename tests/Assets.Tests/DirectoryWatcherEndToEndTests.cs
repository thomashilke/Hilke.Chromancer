using System;
using System.IO;
using System.Threading;
using Hilke.Chromancer.Assets;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

/// <summary>
/// Exercises the real watch -&gt; debounce -&gt; reload -&gt; notify pipeline end-to-end: a
/// real <see cref="FileSystemWatcher"/> (via <see cref="DirectoryWatcher"/>) on a real temp
/// directory, feeding a real <see cref="AssetManager"/> with the real system clock. No fakes
/// anywhere in this file — that's the point of these tests.
/// </summary>
public class DirectoryWatcherEndToEndTests : IDisposable
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory("assets-e2e-").FullName;

    [Fact]
    public void EditingAWatchedFile_HotReloadsItsHandleWithNoRestart()
    {
        var path = Path.Combine(_tempDir, "note.txt");
        File.WriteAllText(path, "v1");

        using var manager = new ManagerScope();
        var handle = manager.AssetManager.Load(path, new TextAssetImporter());
        Assert.Equal("v1", handle.Value);

        using var watcher = new DirectoryWatcher(manager.AssetManager, _tempDir);

        File.WriteAllText(path, "v2");

        var reachedV2 = PollUntil(
            () =>
            {
                manager.AssetManager.ProcessPendingReloads();
                return handle.Value == "v2";
            },
            timeout: TimeSpan.FromSeconds(5)
        );

        Assert.True(
            reachedV2,
            $"expected handle to reach \"v2\", last observed value: \"{handle.Value}\""
        );
    }

    [Fact]
    public void RapidBurstOfWrites_SettlesOnFinalContentWithoutRestart()
    {
        var path = Path.Combine(_tempDir, "burst.txt");
        File.WriteAllText(path, "v0");

        using var manager = new ManagerScope();
        var handle = manager.AssetManager.Load(path, new TextAssetImporter());
        using var watcher = new DirectoryWatcher(manager.AssetManager, _tempDir);

        // Simulate an editor autosaving mid-edit: several writes in quick succession should
        // still converge on whatever was written last, not an intermediate value.
        for (var i = 1; i <= 5; i++)
        {
            File.WriteAllText(path, $"v{i}");
            manager.AssetManager.ProcessPendingReloads();
        }

        var reachedFinal = PollUntil(
            () =>
            {
                manager.AssetManager.ProcessPendingReloads();
                return handle.Value == "v5";
            },
            timeout: TimeSpan.FromSeconds(5)
        );

        Assert.True(
            reachedFinal,
            $"expected handle to settle on \"v5\", last observed value: \"{handle.Value}\""
        );
    }

    private static bool PollUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;

            Thread.Sleep(20);
        }

        return condition();
    }

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    // Keeps the debounce window short so the tests stay fast without needing to sleep for
    // the AssetManager's production-sized (150ms) default.
    private sealed class ManagerScope : IDisposable
    {
        public AssetManager AssetManager { get; } = new(TimeSpan.FromMilliseconds(75));

        public void Dispose() { }
    }
}
