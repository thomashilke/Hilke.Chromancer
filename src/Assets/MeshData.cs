using System;
using System.Collections.Generic;
using System.Numerics;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// One vertex's worth of the geometry attributes the feature plan's Geometry section calls
/// out as the common subset every imported mesh should carry: position, normal, a single
/// UV set, and a tangent (xyz direction + w handedness sign, the standard glTF convention
/// for reconstructing the bitangent as <c>cross(normal, tangent.xyz) * tangent.w</c>).
/// </summary>
public readonly struct MeshVertex : IEquatable<MeshVertex>
{
    public Vector3 Position { get; }
    public Vector3 Normal { get; }
    public Vector2 TexCoord { get; }
    public Vector4 Tangent { get; }

    public MeshVertex(Vector3 position, Vector3 normal, Vector2 texCoord, Vector4 tangent)
    {
        Position = position;
        Normal = normal;
        TexCoord = texCoord;
        Tangent = tangent;
    }

    public bool Equals(MeshVertex other) =>
        Position == other.Position
        && Normal == other.Normal
        && TexCoord == other.TexCoord
        && Tangent == other.Tangent;

    public override bool Equals(object? obj) => obj is MeshVertex other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Position, Normal, TexCoord, Tangent);
}

/// <summary>
/// GL-free, CPU-side indexed triangle mesh — the output of a mesh importer (see
/// <see cref="AssimpMeshSource"/>) before it is uploaded to the GPU. Kept independent of any
/// particular source format and of <c>Rendering</c>'s GL types, the same split
/// <see cref="GlslShaderSource"/>/<see cref="ShaderAssetImporter"/> use for shaders: this
/// class is unit-testable without a GL context; <see cref="MeshAssetImporter"/> is the thin
/// GL-touching layer built on top.
/// </summary>
public sealed class MeshData
{
    public IReadOnlyList<MeshVertex> Vertices { get; }
    public IReadOnlyList<uint> Indices { get; }

    public MeshData(IReadOnlyList<MeshVertex> vertices, IReadOnlyList<uint> indices)
    {
        Vertices = vertices ?? throw new ArgumentNullException(nameof(vertices));
        Indices = indices ?? throw new ArgumentNullException(nameof(indices));
    }
}
