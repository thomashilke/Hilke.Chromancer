using System;
using Hilke.Chromancer.Assets;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Imports a 3D model file's first mesh (see <see cref="AssimpMeshSource"/>, backed by
/// <c>Silk.NET.Assimp</c>) and uploads it into a <see cref="GLMesh"/>. Reload re-runs this
/// exact read+upload path — the same one used for the initial load — via
/// <see cref="AssetManager"/>, same pattern as <see cref="ShaderAssetImporter"/>.
/// </summary>
public sealed class MeshAssetImporter : IAssetImporter<GLMesh>
{
    private readonly GL _gl;

    public MeshAssetImporter(GL gl) => _gl = gl ?? throw new ArgumentNullException(nameof(gl));

    public GLMesh Import(string absolutePath)
    {
        var mesh = AssimpMeshSource.Load(absolutePath);

        var vertexData = new float[mesh.Vertices.Count * GLMesh.FloatsPerVertex];
        var offset = 0;
        foreach (var vertex in mesh.Vertices)
        {
            vertexData[offset++] = vertex.Position.X;
            vertexData[offset++] = vertex.Position.Y;
            vertexData[offset++] = vertex.Position.Z;
            vertexData[offset++] = vertex.Normal.X;
            vertexData[offset++] = vertex.Normal.Y;
            vertexData[offset++] = vertex.Normal.Z;
            vertexData[offset++] = vertex.TexCoord.X;
            vertexData[offset++] = vertex.TexCoord.Y;
            vertexData[offset++] = vertex.Tangent.X;
            vertexData[offset++] = vertex.Tangent.Y;
            vertexData[offset++] = vertex.Tangent.Z;
            vertexData[offset++] = vertex.Tangent.W;
        }

        var indices = new uint[mesh.Indices.Count];
        for (var i = 0; i < indices.Length; i++)
            indices[i] = mesh.Indices[i];

        return new GLMesh(_gl, vertexData, indices);
    }
}
