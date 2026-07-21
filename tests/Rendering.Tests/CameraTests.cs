using System;
using System.Numerics;
using Rendering;
using Xunit;

namespace Rendering.Tests;

public class CameraTests
{
    [Fact]
    public void Constructor_SetsLens()
    {
        var lens = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7);

        var camera = new Camera(lens);

        Assert.Equal(lens.FocalLengthMm, camera.Lens.FocalLengthMm);
        Assert.Equal(lens.FNumber, camera.Lens.FNumber);
    }

    [Fact]
    public void ViewMatrix_DefaultTransform_LooksDownNegativeZFromOrigin()
    {
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));

        var expected = Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY);

        AssertMatrixEqual(expected, camera.ViewMatrix());
    }

    [Fact]
    public void ViewMatrix_TranslatedAndRotatedTransform_MatchesManualLookAt()
    {
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));
        var position = new Vector3(1f, 2f, 3f);
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        camera.Transform.Position = position;
        camera.Transform.Rotation = rotation;

        var expected = Matrix4x4.CreateLookAt(
            position,
            position + Vector3.Transform(-Vector3.UnitZ, rotation),
            Vector3.Transform(Vector3.UnitY, rotation)
        );

        AssertMatrixEqual(expected, camera.ViewMatrix());
    }

    [Fact]
    public void ProjectionMatrix_MatchesHandComputedGLPerspective()
    {
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7))
        {
            FieldOfViewYRadians = MathF.PI / 3f,
            NearPlane = 0.5f,
            FarPlane = 250f,
        };
        const float aspect = 16f / 9f;

        var expected = CreatePerspectiveGLReference(
            camera.FieldOfViewYRadians,
            aspect,
            camera.NearPlane,
            camera.FarPlane
        );

        AssertMatrixEqual(expected, camera.ProjectionMatrix(aspect));
    }

    [Fact]
    public void ProjectionMatrix_DefaultFovNearFar_MatchThePlan()
    {
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));

        Assert.Equal(MathF.PI / 4f, camera.FieldOfViewYRadians, 6);
        Assert.Equal(0.1f, camera.NearPlane, 6);
        Assert.Equal(100f, camera.FarPlane, 6);
    }

    /// <summary>Independent reference implementation of the GL perspective matrix (same
    /// formula as <c>CameraMath.CreatePerspectiveGL</c>, reproduced here because that type is
    /// internal to <c>Rendering</c> and not exposed via <c>InternalsVisibleTo</c>) — exercises
    /// <see cref="Camera.ProjectionMatrix"/> as a black box against known math, same style as
    /// <c>TransformTests</c> hand-composing the expected matrix.</summary>
    private static Matrix4x4 CreatePerspectiveGLReference(
        float fovYRadians,
        float aspect,
        float near,
        float far
    )
    {
        var f = 1f / MathF.Tan(fovYRadians / 2f);
        return new Matrix4x4(
            f / aspect,
            0f,
            0f,
            0f,
            0f,
            f,
            0f,
            0f,
            0f,
            0f,
            (far + near) / (near - far),
            -1f,
            0f,
            0f,
            (2f * far * near) / (near - far),
            0f
        );
    }

    private static void AssertMatrixEqual(Matrix4x4 expected, Matrix4x4 actual)
    {
        Assert.Equal(expected.M11, actual.M11, 5);
        Assert.Equal(expected.M12, actual.M12, 5);
        Assert.Equal(expected.M13, actual.M13, 5);
        Assert.Equal(expected.M14, actual.M14, 5);
        Assert.Equal(expected.M21, actual.M21, 5);
        Assert.Equal(expected.M22, actual.M22, 5);
        Assert.Equal(expected.M23, actual.M23, 5);
        Assert.Equal(expected.M24, actual.M24, 5);
        Assert.Equal(expected.M31, actual.M31, 5);
        Assert.Equal(expected.M32, actual.M32, 5);
        Assert.Equal(expected.M33, actual.M33, 5);
        Assert.Equal(expected.M34, actual.M34, 5);
        Assert.Equal(expected.M41, actual.M41, 5);
        Assert.Equal(expected.M42, actual.M42, 5);
        Assert.Equal(expected.M43, actual.M43, 5);
        Assert.Equal(expected.M44, actual.M44, 5);
    }
}
