namespace Hilke.Chromancer.Assets;

/// <summary>
/// Imports an asset of type <typeparamref name="T"/> from an absolute file path. Called
/// both for the initial <see cref="AssetManager.Load{T}"/> and for every reload triggered
/// by a file change — the two paths are deliberately identical so hot-reload can never
/// drift from cold-load behavior.
/// </summary>
public interface IAssetImporter<T>
{
    T Import(string absolutePath);
}
