using System;
using System.Numerics;

namespace Rendering;

/// <summary>
/// World placement (a <see cref="Rendering.Transform"/>) composed with the lens/sensor optics
/// of a <see cref="ThinLensCamera"/> and the field-of-view/clip-plane parameters needed to
/// build a projection matrix. <see cref="ThinLensCamera"/> stays optics/sensor-only on
/// purpose (see its own doc comment); <see cref="Camera"/> is the seam that adds "where is
/// this camera in the world, and what does it see" on top of that.
/// </summary>
public sealed class Camera
{
    public Transform Transform { get; } = new();
    public ThinLensCamera Lens { get; set; }
    public float FieldOfViewYRadians { get; set; } = MathF.PI / 4f;
    public float NearPlane { get; set; } = 0.1f;
    public float FarPlane { get; set; } = 100f;

    public Camera(ThinLensCamera lens) => Lens = lens;

    public Matrix4x4 ViewMatrix() =>
        Matrix4x4.CreateLookAt(
            Transform.Position,
            Transform.Position + Vector3.Transform(-Vector3.UnitZ, Transform.Rotation),
            Vector3.Transform(Vector3.UnitY, Transform.Rotation)
        );

    public Matrix4x4 ProjectionMatrix(float aspect) =>
        CameraMath.CreatePerspectiveGL(FieldOfViewYRadians, aspect, NearPlane, FarPlane);
}
