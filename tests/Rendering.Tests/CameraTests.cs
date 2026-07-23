using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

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
        // FieldOfViewYRadians/NearPlane are derived from the lens (not independently
        // settable); only FarPlane is a free camera-level knob.
        var lens = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 36.0);
        var camera = new Camera(lens) { FarPlane = 250f };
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
    public void FieldOfViewYRadians_DelegatesToLens()
    {
        var lens = new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 24.0);
        var camera = new Camera(lens);

        Assert.Equal((float)lens.FieldOfViewYRadians, camera.FieldOfViewYRadians, 6);
    }

    [Fact]
    public void FieldOfViewYRadians_TracksLensReassignment()
    {
        // Not cached at construction -- reassigning Lens (e.g. switching lenses at runtime)
        // must immediately change the reported field of view.
        var camera = new Camera(
            new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 24.0)
        );
        var telephotoFov = camera.FieldOfViewYRadians;

        camera.Lens = new ThinLensCamera(24.0, 2.8, SellmeierGlass.NBk7, sensorHeightMm: 24.0);

        // Shorter focal length -> wider field of view for the same sensor size.
        Assert.True(camera.FieldOfViewYRadians > telephotoFov);
    }

    [Fact]
    public void NearPlane_IsLensFocalLengthConvertedFromMillimetersToWorldUnits()
    {
        // Near plane is taken to be the physical lens/aperture plane: the eye sits at the
        // sensor (see ThinLensCamera's "sensor at the focal plane" model), so the lens is
        // exactly one focal length away -- 50mm -> 0.05 world units (1 unit = 1 meter).
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));

        Assert.Equal(0.05f, camera.NearPlane, 6);
    }

    [Fact]
    public void MillimetersToWorldUnits_MatchesNearPlaneConversionRatio()
    {
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));

        Assert.Equal(
            camera.NearPlane,
            camera.MillimetersToWorldUnits(camera.Lens.FocalLengthMm),
            6
        );
    }

    [Fact]
    public void WorldUnitsToMillimeters_IsInverseOfMillimetersToWorldUnits()
    {
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));
        const double originalMm = 5190.0;

        var worldUnits = camera.MillimetersToWorldUnits(originalMm);
        var roundTripMm = camera.WorldUnitsToMillimeters(worldUnits);

        Assert.Equal(originalMm, roundTripMm, 2);
    }

    [Fact]
    public void ProjectionMatrix_DefaultFarPlane_MatchesThePlan()
    {
        var camera = new Camera(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));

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
