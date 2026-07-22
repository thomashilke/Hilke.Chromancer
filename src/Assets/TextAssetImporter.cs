using System.IO;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Trivial <see cref="IAssetImporter{T}"/> that reads a file's full text content. Exists to
/// prove the watch -&gt; debounce -&gt; reload -&gt; notify pipeline end-to-end before any
/// real (GPU-backed) asset kind is wired up.
/// </summary>
public sealed class TextAssetImporter : IAssetImporter<string>
{
    public string Import(string absolutePath) => File.ReadAllText(absolutePath);
}
