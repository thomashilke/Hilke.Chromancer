using System;
using System.Numerics;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Generates a unit-radius UV sphere's interleaved vertex/index data in the exact layout
/// <see cref="GLMesh"/> expects (position, normal, texcoord, tangent — see
/// <see cref="GLMesh.FloatsPerVertex"/>). Kept GL-free, like <c>Hilke.Chromancer.Assets.MeshData</c>, so the
/// geometry itself is unit-testable without a GL context; it exists to give
/// <see cref="SpectralShadingPass"/> a validation scene (a single Lambertian sphere, per the
/// feature plan) before any real asset-imported mesh is wired in.
/// </summary>
public static class SphereMeshGenerator
{
    /// <summary>Builds a unit-radius UV sphere with <paramref name="latitudeSegments"/> x
    /// <paramref name="longitudeSegments"/> quads (each split into two triangles), centered
    /// at the origin with the pole axis along +Y.</summary>
    public static (float[] InterleavedVertices, uint[] Indices) Create(
        int latitudeSegments = 32,
        int longitudeSegments = 48
    )
    {
        if (latitudeSegments < 2)
            throw new ArgumentOutOfRangeException(nameof(latitudeSegments));
        if (longitudeSegments < 3)
            throw new ArgumentOutOfRangeException(nameof(longitudeSegments));

        var verticesPerRow = longitudeSegments + 1;
        var vertexCount = (latitudeSegments + 1) * verticesPerRow;
        var vertices = new float[vertexCount * GLMesh.FloatsPerVertex];

        var offset = 0;
        for (var lat = 0; lat <= latitudeSegments; lat++)
        {
            var v = (float)lat / latitudeSegments;
            var theta = v * MathF.PI; // 0 (north pole, +Y) .. pi (south pole, -Y)
            var sinTheta = MathF.Sin(theta);
            var cosTheta = MathF.Cos(theta);

            for (var lon = 0; lon <= longitudeSegments; lon++)
            {
                var u = (float)lon / longitudeSegments;
                var phi = u * 2f * MathF.PI;
                var sinPhi = MathF.Sin(phi);
                var cosPhi = MathF.Cos(phi);

                // Unit sphere: position and (outward) normal coincide.
                var normal = new Vector3(sinTheta * cosPhi, cosTheta, sinTheta * sinPhi);
                var tangent = Vector3.Normalize(new Vector3(-sinPhi, 0f, cosPhi));

                vertices[offset++] = normal.X;
                vertices[offset++] = normal.Y;
                vertices[offset++] = normal.Z;
                vertices[offset++] = normal.X;
                vertices[offset++] = normal.Y;
                vertices[offset++] = normal.Z;
                vertices[offset++] = u;
                vertices[offset++] = v;
                vertices[offset++] = tangent.X;
                vertices[offset++] = tangent.Y;
                vertices[offset++] = tangent.Z;
                vertices[offset++] = 1f; // tangent.w handedness
            }
        }

        var indices = new uint[latitudeSegments * longitudeSegments * 6];
        var index = 0;
        for (var lat = 0; lat < latitudeSegments; lat++)
        {
            for (var lon = 0; lon < longitudeSegments; lon++)
            {
                var row0 = (uint)(lat * verticesPerRow);
                var row1 = (uint)((lat + 1) * verticesPerRow);

                var a = row0 + (uint)lon;
                var b = row1 + (uint)lon;
                var c = row1 + (uint)lon + 1;
                var d = row0 + (uint)lon + 1;

                indices[index++] = a;
                indices[index++] = b;
                indices[index++] = d;
                indices[index++] = b;
                indices[index++] = c;
                indices[index++] = d;
            }
        }

        return (vertices, indices);
    }
}
