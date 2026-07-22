using System;
using System.IO;
using Hilke.Chromancer.Assets;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

public class AssetManagerTests
{
    // Fake clock: tests drive time explicitly instead of sleeping, so the whole suite is
    // fast and never flaky on a loaded CI box.
    private sealed class FakeClock
    {
        public DateTimeOffset Now { get; private set; } = DateTimeOffset.UnixEpoch;

        public DateTimeOffset Get() => Now;

        public void Advance(TimeSpan by) => Now += by;
    }

    private static string TempPath(string name) => Path.Combine(Path.GetTempPath(), name);

    [Fact]
    public void Load_ReturnsHandleWithImportedInitialValue()
    {
        var manager = new AssetManager();
        var importer = FakeImporter<string>.Returning("hello");

        var handle = manager.Load(TempPath("a.txt"), importer);

        Assert.Equal("hello", handle.Value);
        Assert.Equal(1, importer.ImportCount);
    }

    [Fact]
    public void Load_SamePath_ReturnsSameHandleInstanceAndDoesNotReimport()
    {
        var manager = new AssetManager();
        var importer = FakeImporter<string>.Returning("hello");
        var path = TempPath("a.txt");

        var first = manager.Load(path, importer);
        var second = manager.Load(path, importer);

        Assert.Same(first, second);
        Assert.Equal(1, importer.ImportCount);
    }

    [Fact]
    public void Load_SamePathDifferentType_Throws()
    {
        var manager = new AssetManager();
        var path = TempPath("a.txt");
        manager.Load(path, FakeImporter<string>.Returning("hello"));

        Assert.Throws<InvalidOperationException>(() =>
            manager.Load(path, FakeImporter<int>.Returning(1))
        );
    }

    [Fact]
    public void NotifyChanged_ForUntrackedPath_IsIgnored()
    {
        var clock = new FakeClock();
        var manager = new AssetManager(TimeSpan.FromMilliseconds(50), clock.Get);

        manager.NotifyChanged(TempPath("never-loaded.txt"));
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var reloaded = manager.ProcessPendingReloads();

        Assert.Empty(reloaded);
    }

    [Fact]
    public void NotifyChanged_BeforeDebounceWindowElapses_DoesNotReloadYet()
    {
        var clock = new FakeClock();
        var manager = new AssetManager(TimeSpan.FromMilliseconds(100), clock.Get);
        var importer = FakeImporter<string>.Returning("v1");
        var path = TempPath("a.txt");
        var handle = manager.Load(path, importer);

        manager.NotifyChanged(path);
        clock.Advance(TimeSpan.FromMilliseconds(50)); // still inside the debounce window
        var reloaded = manager.ProcessPendingReloads();

        Assert.Empty(reloaded);
        Assert.Equal("v1", handle.Value);
        Assert.Equal(1, importer.ImportCount);
    }

    [Fact]
    public void NotifyChanged_AfterDebounceWindowElapses_Reloads()
    {
        var clock = new FakeClock();
        var manager = new AssetManager(TimeSpan.FromMilliseconds(100), clock.Get);
        var version = 1;
        var importer = new FakeImporter<string>(_ => $"v{version}");
        var path = TempPath("a.txt");
        var handle = manager.Load(path, importer);

        var reloadedEvents = new System.Collections.Generic.List<string>();
        manager.AssetReloaded += reloadedEvents.Add;

        version = 2;
        manager.NotifyChanged(path);
        clock.Advance(TimeSpan.FromMilliseconds(150));
        var reloaded = manager.ProcessPendingReloads();

        Assert.Equal(new[] { path }, reloaded);
        Assert.Equal("v2", handle.Value);
        Assert.Equal(2, importer.ImportCount);
        Assert.Equal(new[] { path }, reloadedEvents);
    }

    [Fact]
    public void NotifyChanged_RepeatedBurstsWithinWindow_CoalesceIntoOneReload()
    {
        var clock = new FakeClock();
        var manager = new AssetManager(TimeSpan.FromMilliseconds(100), clock.Get);
        var version = 0;
        var importer = new FakeImporter<int>(_ => version);
        var path = TempPath("a.txt");
        var handle = manager.Load(path, importer);
        Assert.Equal(1, importer.ImportCount);

        // Simulate an editor's burst of writes: each notification within the window
        // pushes the deadline further out, so nothing should reload until the burst quiets.
        for (var i = 1; i <= 5; i++)
        {
            version = i;
            manager.NotifyChanged(path);
            clock.Advance(TimeSpan.FromMilliseconds(30)); // < debounce window
            Assert.Empty(manager.ProcessPendingReloads());
        }

        clock.Advance(TimeSpan.FromMilliseconds(150)); // quiet period elapses
        var reloaded = manager.ProcessPendingReloads();

        Assert.Equal(new[] { path }, reloaded);
        Assert.Equal(5, handle.Value); // picked up the final write, not an intermediate one
        Assert.Equal(2, importer.ImportCount); // initial load + exactly one coalesced reload
    }

    [Fact]
    public void Reload_WhenImporterThrows_KeepsLastGoodValueAndRaisesFailure()
    {
        var clock = new FakeClock();
        var manager = new AssetManager(TimeSpan.FromMilliseconds(50), clock.Get);
        var shouldThrow = false;
        var importer = new FakeImporter<string>(_ =>
            shouldThrow ? throw new InvalidDataException("bad") : "good"
        );
        var path = TempPath("a.txt");
        var handle = manager.Load(path, importer);

        (string Path, Exception Error)? failure = null;
        manager.AssetReloadFailed += (p, ex) => failure = (p, ex);
        var reloadedRaised = false;
        manager.AssetReloaded += _ => reloadedRaised = true;

        shouldThrow = true;
        manager.NotifyChanged(path);
        clock.Advance(TimeSpan.FromMilliseconds(100));
        var reloaded = manager.ProcessPendingReloads();

        Assert.Empty(reloaded);
        Assert.False(reloadedRaised);
        Assert.Equal("good", handle.Value); // unchanged: last-good value survives a failed reload
        Assert.NotNull(failure);
        Assert.Equal(path, failure!.Value.Path);
        Assert.IsType<InvalidDataException>(failure.Value.Error);
    }

    [Fact]
    public void ProcessPendingReloads_WithNothingPending_ReturnsEmpty()
    {
        var manager = new AssetManager();

        Assert.Empty(manager.ProcessPendingReloads());
    }
}
