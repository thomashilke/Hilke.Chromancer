using System;
using System.Numerics;
using Silk.NET.Assimp;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Loads the first mesh of a 3D model file into a GL-free <see cref="MeshData"/>, via
/// <c>Silk.NET.Assimp</c> — raw P/Invoke bindings to the native <c>libassimp</c> import
/// library, the same "hand-rolled bindings to a native C library" style this repo already
/// uses for X11/XInput2 (see <c>XInput2Input/Bindings.cs</c>). Assimp itself supports ~40
/// formats (glTF, OBJ, FBX, ...), so this importer is format-agnostic; which one a given
/// asset uses is just its file extension. Requires the native <c>libassimp</c> shared
/// library to be installed (e.g. Debian/Ubuntu's <c>libassimp5</c> package) — a system
/// dependency, not a NuGet one, exactly like <c>libX11</c>/<c>libXi</c> for the input
/// backend. Kept free of any <c>Rendering</c>/GL dependency — no upload — so the split
/// mirrors <see cref="GlslShaderSource"/>/<see cref="ShaderAssetImporter"/>:
/// <see cref="MeshAssetImporter"/> is the thin GPU-upload layer built on top.
/// </summary>
public static class AssimpMeshSource
{
    private const PostProcessSteps ImportFlags =
        PostProcessSteps.Triangulate
        | PostProcessSteps.JoinIdenticalVertices
        | PostProcessSteps.CalculateTangentSpace
        | PostProcessSteps.GenerateSmoothNormals
        | PostProcessSteps.FlipUVs;

    private static readonly Vector4 DefaultTangent = new(1f, 0f, 0f, 1f);

    public static unsafe MeshData Load(string absolutePath)
    {
        using var assimp = Assimp.GetApi();

        var scene = assimp.ImportFile(absolutePath, (uint)ImportFlags);
        if (
            scene is null
            || (scene->MFlags & Assimp.SceneFlagsIncomplete) != 0
            || scene->MRootNode is null
        )
        {
            var error = assimp.GetErrorStringS();
            throw new FormatException($"'{absolutePath}': Assimp import failed: {error}");
        }

        try
        {
            if (scene->MNumMeshes == 0)
                throw new FormatException($"'{absolutePath}' contains no meshes.");

            var mesh = scene->MMeshes[0];
            var hasTexCoords = mesh->MTextureCoords[0] is not null;
            var hasTangents = mesh->MTangents is not null;

            var vertices = new MeshVertex[mesh->MNumVertices];
            for (var i = 0; i < vertices.Length; i++)
            {
                var position = mesh->MVertices[i];
                var normal = mesh->MNormals[i];
                var texCoord = hasTexCoords
                    ? new Vector2(mesh->MTextureCoords[0][i].X, mesh->MTextureCoords[0][i].Y)
                    : Vector2.Zero;
                var tangent = hasTangents ? new Vector4(mesh->MTangents[i], 1f) : DefaultTangent;

                vertices[i] = new MeshVertex(position, normal, texCoord, tangent);
            }

            var indices = new uint[mesh->MNumFaces * 3];
            var indexOffset = 0;
            for (var f = 0; f < mesh->MNumFaces; f++)
            {
                var face = mesh->MFaces[f];
                // ImportFlags always includes Triangulate, so every face has exactly 3
                // indices; guarding anyway rather than trusting an external file blindly.
                if (face.MNumIndices != 3)
                    throw new FormatException(
                        $"'{absolutePath}': expected triangulated faces, got one with {face.MNumIndices} indices."
                    );

                indices[indexOffset++] = face.MIndices[0];
                indices[indexOffset++] = face.MIndices[1];
                indices[indexOffset++] = face.MIndices[2];
            }

            return new MeshData(vertices, indices);
        }
        finally
        {
            assimp.ReleaseImport(scene);
        }
    }
}
