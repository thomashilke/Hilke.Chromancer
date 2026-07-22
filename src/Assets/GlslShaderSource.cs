using System;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Splits a single hot-reloadable GLSL source file into its vertex and fragment stages.
/// Convention: the file contains exactly one <c>#pragma vertex</c> and one
/// <c>#pragma fragment</c> marker line (in either order); everything from a marker up to
/// the next marker (or end of file) is that stage's source. Kept GL-free — no <c>GL</c>
/// instance, no compilation — so the parsing rule is unit-testable without a real graphics
/// context; <see cref="ShaderAssetImporter"/> is the thin GL-touching layer built on top.
/// </summary>
public static class GlslShaderSource
{
    public const string VertexMarker = "#pragma vertex";
    public const string FragmentMarker = "#pragma fragment";

    public static (string Vertex, string Fragment) Split(string source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var vertexIndex = source.IndexOf(VertexMarker, StringComparison.Ordinal);
        var fragmentIndex = source.IndexOf(FragmentMarker, StringComparison.Ordinal);

        if (vertexIndex < 0 || fragmentIndex < 0)
            throw new FormatException(
                $"Shader source must contain both a '{VertexMarker}' and a '{FragmentMarker}' marker line."
            );

        string vertex;
        string fragment;
        if (vertexIndex < fragmentIndex)
        {
            vertex = source[(vertexIndex + VertexMarker.Length)..fragmentIndex];
            fragment = source[(fragmentIndex + FragmentMarker.Length)..];
        }
        else
        {
            fragment = source[(fragmentIndex + FragmentMarker.Length)..vertexIndex];
            vertex = source[(vertexIndex + VertexMarker.Length)..];
        }

        return (vertex.Trim(), fragment.Trim());
    }
}
