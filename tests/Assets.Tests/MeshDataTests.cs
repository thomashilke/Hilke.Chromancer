using System;
using System.Numerics;
using Xunit;

namespace Hilke.Chromancer.Assets.Tests;

/// <summary>
/// Covers <see cref="MeshVertex"/>/<see cref="MeshData"/> in isolation — plain, GL-free,
/// Assimp-free data carriers, so unlike <see cref="AssimpMeshSource"/> (which needs the
/// native <c>libassimp</c> library and so isn't exercised by this automated suite, same as
/// <c>ShaderAssetImporter</c>'s GL dependency) these are safe to unit-test anywhere.
/// </summary>
public class MeshDataTests
{
    [Fact]
    public void MeshVertex_Equals_ComparesAllFourAttributes()
    {
        var a = new MeshVertex(
            new Vector3(1, 2, 3),
            new Vector3(0, 0, 1),
            new Vector2(0.5f, 0.5f),
            new Vector4(1, 0, 0, 1)
        );
        var b = new MeshVertex(
            new Vector3(1, 2, 3),
            new Vector3(0, 0, 1),
            new Vector2(0.5f, 0.5f),
            new Vector4(1, 0, 0, 1)
        );
        var differentPosition = new MeshVertex(
            new Vector3(9, 2, 3),
            new Vector3(0, 0, 1),
            new Vector2(0.5f, 0.5f),
            new Vector4(1, 0, 0, 1)
        );

        Assert.Equal(a, b);
        Assert.NotEqual(a, differentPosition);
    }

    [Fact]
    public void MeshData_ExposesVerticesAndIndicesVerbatim()
    {
        var vertices = new[]
        {
            new MeshVertex(Vector3.Zero, Vector3.UnitZ, Vector2.Zero, new Vector4(1, 0, 0, 1)),
        };
        var indices = new uint[] { 0, 0, 0 };

        var mesh = new MeshData(vertices, indices);

        Assert.Same(vertices, mesh.Vertices);
        Assert.Same(indices, mesh.Indices);
    }

    [Fact]
    public void MeshData_NullVertices_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new MeshData(null!, Array.Empty<uint>()));
    }

    [Fact]
    public void MeshData_NullIndices_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new MeshData(Array.Empty<MeshVertex>(), null!));
    }
}
