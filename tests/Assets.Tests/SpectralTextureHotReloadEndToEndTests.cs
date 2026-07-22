using System;
using System.IO;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

/// <summary>
/// Proves <see cref="SpectralImageSource"/> is routed through the same real watch -&gt;
/// debounce -&gt; reload -&gt; notify pipeline shader hot-reload uses (<see cref="AssetManager"/>
/// + <see cref="DirectoryWatcher"/>, no fakes) — the checklist's "both routed through the
/// same watch/reload pipeline as shaders" requirement for texture assets. Wraps
/// <see cref="SpectralImageSource.Load"/> in a GL-free <see cref="IAssetImporter{T}"/>
/// adapter so this runs without a graphics context; <see cref="SpectralTextureAssetImporter"/>
/// (production code) only adds a GPU upload on top of the exact same
/// <see cref="SpectralImageSource.Load"/> call.
/// </summary>
public class SpectralTextureHotReloadEndToEndTests : IDisposable
{
    private static readonly string FixturesDir = Path.Combine(
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!,
        "Fixtures"
    );

    private readonly string _tempDir = Directory
        .CreateTempSubdirectory("spectral-texture-e2e-")
        .FullName;

    private sealed class ImageImporter : IAssetImporter<SpectralTextureData>
    {
        public SpectralTextureData Import(string absolutePath) =>
            SpectralImageSource.Load(absolutePath);
    }

    [Fact]
    public void EditingAWatchedImageFile_HotReloadsItsCoefficientsWithNoRestart()
    {
        var path = Path.Combine(_tempDir, "albedo.png");
        File.Copy(Path.Combine(FixturesDir, "white-1x1.png"), path);

        var manager = new AssetManager(TimeSpan.FromMilliseconds(75));
        var handle = manager.Load(path, new ImageImporter());
        var whiteC0 = handle.Value.Coefficients[0];

        using var watcher = new DirectoryWatcher(manager, _tempDir);

        File.Copy(Path.Combine(FixturesDir, "black-1x1.png"), path, overwrite: true);

        var reloaded = PollUntil(
            () =>
            {
                manager.ProcessPendingReloads();
                return handle.Value.Coefficients[0] != whiteC0;
            },
            timeout: TimeSpan.FromSeconds(5)
        );

        Assert.True(
            reloaded,
            $"expected coefficients to change after reload, C0 stayed {handle.Value.Coefficients[0]}"
        );
        // White fits a near-zero/positive C0 (sigmoid(C0) ~ 1); black fits a strongly
        // negative one (sigmoid(C0) ~ 0) — the reload should move it in that direction.
        Assert.True(
            handle.Value.Coefficients[0] < whiteC0,
            $"expected black's C0 ({handle.Value.Coefficients[0]}) < white's C0 ({whiteC0})"
        );
    }

    private static bool PollUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(10);
        }
        return condition();
    }

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);
}
