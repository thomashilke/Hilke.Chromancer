using System;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Thin RAII wrapper bundling a <see cref="GLVertexArray"/>, an interleaved-vertex
/// <see cref="GLBuffer"/>, and an index <see cref="GLBuffer"/> for one indexed triangle
/// mesh. Vertex layout is fixed and documented rather than configurable, matching the
/// prototype-grade "one mesh format" scope of the feature plan's mesh hot-reload step:
/// position (vec3, location 0), normal (vec3, location 1), texcoord (vec2, location 2),
/// tangent (vec4, location 3), interleaved, stride <see cref="FloatsPerVertex"/> floats —
/// the same attribute set <c>Hilke.Chromancer.Assets.MeshData</c>/<c>Hilke.Chromancer.Assets.MeshVertex</c> carry, which
/// <c>Hilke.Chromancer.Assets.MeshAssetImporter</c> flattens into this layout before constructing a
/// <see cref="GLMesh"/>. Deletes all three GL objects deterministically on
/// <see cref="Dispose"/>.
/// </summary>
public sealed class GLMesh : IDisposable
{
    public const int FloatsPerVertex = 3 + 3 + 2 + 4; // position, normal, texcoord, tangent

    private readonly GLVertexArray _vao;
    private readonly GLBuffer _vertexBuffer;
    private readonly GLBuffer _indexBuffer;
    private bool _disposed;

    public int IndexCount { get; }

    public unsafe GLMesh(GL gl, ReadOnlySpan<float> interleavedVertices, ReadOnlySpan<uint> indices)
    {
        ArgumentNullException.ThrowIfNull(gl);
        if (interleavedVertices.Length % FloatsPerVertex != 0)
            throw new ArgumentException(
                $"Vertex data length must be a multiple of {FloatsPerVertex} floats "
                    + "(position+normal+texcoord+tangent).",
                nameof(interleavedVertices)
            );

        IndexCount = indices.Length;

        _vao = new GLVertexArray(gl);
        _vao.Bind();

        _vertexBuffer = new GLBuffer(gl, BufferTargetARB.ArrayBuffer);
        _vertexBuffer.SetData(interleavedVertices, BufferUsageARB.StaticDraw);

        _indexBuffer = new GLBuffer(gl, BufferTargetARB.ElementArrayBuffer);
        _indexBuffer.SetData(indices, BufferUsageARB.StaticDraw);

        var stride = (uint)(FloatsPerVertex * sizeof(float));
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(
            1,
            3,
            VertexAttribPointerType.Float,
            false,
            stride,
            (void*)(3 * sizeof(float))
        );
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(
            2,
            2,
            VertexAttribPointerType.Float,
            false,
            stride,
            (void*)(6 * sizeof(float))
        );
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(
            3,
            4,
            VertexAttribPointerType.Float,
            false,
            stride,
            (void*)(8 * sizeof(float))
        );
        gl.EnableVertexAttribArray(3);
    }

    public void Bind() => _vao.Bind();

    public void Dispose()
    {
        if (_disposed)
            return;

        _indexBuffer.Dispose();
        _vertexBuffer.Dispose();
        _vao.Dispose();
        _disposed = true;
    }
}
