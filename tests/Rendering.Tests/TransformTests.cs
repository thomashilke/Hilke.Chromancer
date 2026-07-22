using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class TransformTests
{
    [Fact]
    public void LocalToWorld_DefaultTransform_IsIdentity()
    {
        var transform = new Transform();

        AssertMatrixEqual(Matrix4x4.Identity, transform.LocalToWorld);
    }

    [Fact]
    public void LocalToWorld_ComposesScaleRotationTranslationInOrder()
    {
        var position = new Vector3(1f, 2f, 3f);
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        var scale = new Vector3(2f, 3f, 4f);
        var transform = new Transform
        {
            Position = position,
            Rotation = rotation,
            Scale = scale,
        };

        var expected =
            Matrix4x4.CreateScale(scale)
            * Matrix4x4.CreateFromQuaternion(rotation)
            * Matrix4x4.CreateTranslation(position);

        AssertMatrixEqual(expected, transform.LocalToWorld);
    }

    [Fact]
    public void LocalToWorld_TranslationOnly_MovesOrigin()
    {
        var transform = new Transform { Position = new Vector3(5f, -1f, 2f) };

        var transformed = Vector3.Transform(Vector3.Zero, transform.LocalToWorld);

        Assert.Equal(5f, transformed.X, 5);
        Assert.Equal(-1f, transformed.Y, 5);
        Assert.Equal(2f, transformed.Z, 5);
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
