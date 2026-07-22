using System;
using System.IO;
using Hilke.Chromancer.Assets;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Imports a single-file GLSL shader (see <see cref="GlslShaderSource"/> for the
/// <c>#pragma vertex</c>/<c>#pragma fragment</c> convention) and compiles it into a linked
/// <see cref="GLShaderProgram"/>. Reload re-runs this exact read+compile path — the same
/// one used for the initial load — via <see cref="Hilke.Chromancer.Assets.AssetManager"/>.
///
/// <see cref="GLShaderProgram.Compile"/> throws with the GL compiler/linker info log on
/// failure. Because <see cref="Hilke.Chromancer.Assets.AssetManager"/> only swaps a <see cref="Handle{T}"/>'s
/// value after <see cref="Import"/> returns successfully, a failed reload leaves the
/// previously compiled (last-good) program in place and surfaces the error via
/// <see cref="Hilke.Chromancer.Assets.AssetManager.AssetReloadFailed"/> instead of crashing or blanking the
/// view — the "fallback-to-last-good-binary" behavior requires no extra logic here.
/// </summary>
public sealed class ShaderAssetImporter : IAssetImporter<GLShaderProgram>
{
    private readonly GL _gl;

    public ShaderAssetImporter(GL gl) => _gl = gl ?? throw new ArgumentNullException(nameof(gl));

    public GLShaderProgram Import(string absolutePath)
    {
        var (vertex, fragment) = GlslShaderSource.Split(File.ReadAllText(absolutePath));
        return GLShaderProgram.Compile(_gl, vertex, fragment);
    }
}
