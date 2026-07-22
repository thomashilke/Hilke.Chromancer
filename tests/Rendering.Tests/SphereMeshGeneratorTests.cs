using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class SphereMeshGeneratorTests
{
    [Fact]
    public void Create_ProducesVertexAndIndexCountsMatchingTheGrid()
    {
        var (vertices, indices) = SphereMeshGenerator.Create(
            latitudeSegments: 4,
            longitudeSegments: 6
        );

        var expectedVertexCount = (4 + 1) * (6 + 1);
        Assert.Equal(expectedVertexCount * GLMesh.FloatsPerVertex, vertices.Length);
        Assert.Equal(4 * 6 * 6, indices.Length);
    }

    [Fact]
    public void Create_AllIndicesAreWithinVertexRange()
    {
        var (vertices, indices) = SphereMeshGenerator.Create(
            latitudeSegments: 8,
            longitudeSegments: 12
        );
        var vertexCount = vertices.Length / GLMesh.FloatsPerVertex;

        Assert.All(indices, i => Assert.True(i < (uint)vertexCount));
    }

    [Fact]
    public void Create_EveryVertexLiesOnTheUnitSphere()
    {
        var (vertices, _) = SphereMeshGenerator.Create(latitudeSegments: 6, longitudeSegments: 10);

        for (var offset = 0; offset < vertices.Length; offset += GLMesh.FloatsPerVertex)
        {
            var position = new Vector3(
                vertices[offset],
                vertices[offset + 1],
                vertices[offset + 2]
            );
            Assert.Equal(1.0, position.Length(), 5);
        }
    }

    [Fact]
    public void Create_NormalEqualsPositionOnAUnitSphere()
    {
        var (vertices, _) = SphereMeshGenerator.Create(latitudeSegments: 6, longitudeSegments: 10);

        for (var offset = 0; offset < vertices.Length; offset += GLMesh.FloatsPerVertex)
        {
            var position = new Vector3(
                vertices[offset],
                vertices[offset + 1],
                vertices[offset + 2]
            );
            var normal = new Vector3(
                vertices[offset + 3],
                vertices[offset + 4],
                vertices[offset + 5]
            );
            Assert.Equal(position, normal);
        }
    }

    [Fact]
    public void Create_TangentIsUnitLengthAndOrthogonalToNormal()
    {
        var (vertices, _) = SphereMeshGenerator.Create(latitudeSegments: 6, longitudeSegments: 10);

        for (var offset = 0; offset < vertices.Length; offset += GLMesh.FloatsPerVertex)
        {
            var normal = new Vector3(
                vertices[offset + 3],
                vertices[offset + 4],
                vertices[offset + 5]
            );
            var tangent = new Vector3(
                vertices[offset + 8],
                vertices[offset + 9],
                vertices[offset + 10]
            );

            Assert.Equal(1.0, tangent.Length(), 5);
            Assert.Equal(0.0, Vector3.Dot(normal, tangent), 5);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void Create_TooFewLatitudeSegments_Throws(int latitudeSegments)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SphereMeshGenerator.Create(latitudeSegments, 6)
        );
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void Create_TooFewLongitudeSegments_Throws(int longitudeSegments)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            SphereMeshGenerator.Create(6, longitudeSegments)
        );
    }
}
