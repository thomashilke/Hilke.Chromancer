using System;
using System.Numerics;
using Hilke.Chromancer.Rendering;
using Hilke.Chromancer.Spectral;
using Silk.NET.Input;
using Xunit;

namespace Hilke.Chromancer.Rendering.Tests;

public class TurntableCameraControllerTests
{
    private static Camera NewCamera() => new(new ThinLensCamera(50.0, 2.8, SellmeierGlass.NBk7));

    [Fact]
    public void Constructor_Default_PlacesCameraOnPositiveZLookingAtOrigin()
    {
        var camera = NewCamera();

        _ = new TurntableCameraController(camera, distanceWorld: 3f);

        Assert.Equal(new Vector3(0f, 0f, 3f), camera.Transform.Position);
        AssertQuaternionEqual(Quaternion.Identity, camera.Transform.Rotation);
    }

    [Fact]
    public void Constructor_NonDefaultTarget_OrbitsAroundTarget()
    {
        var camera = NewCamera();
        var target = new Vector3(1f, 2f, -3f);

        _ = new TurntableCameraController(camera, target: target, distanceWorld: 5f);

        Assert.Equal(target + new Vector3(0f, 0f, 5f), camera.Transform.Position);
    }

    [Fact]
    public void Constructor_DistanceBelowMinimum_ClampsToMinimum()
    {
        var camera = NewCamera();

        var controller = new TurntableCameraController(
            camera,
            distanceWorld: 0.001f,
            minDistanceWorld: 0.5f
        );

        Assert.Equal(0.5f, controller.DistanceWorld);
    }

    [Fact]
    public void Constructor_NonPositiveMinDistance_Throws()
    {
        var camera = NewCamera();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TurntableCameraController(camera, minDistanceWorld: 0f)
        );
    }

    [Fact]
    public void OnMouseMove_WithoutMouseDown_DoesNotMoveCamera()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(camera, distanceWorld: 3f);
        var mouse = new FakeMouse(deviceId: 1, position: new Vector2(0f, 0f));
        var positionBefore = camera.Transform.Position;

        controller.OnMouseMove(mouse, new Vector2(100f, 50f));

        Assert.Equal(positionBefore, camera.Transform.Position);
    }

    [Fact]
    public void LeftDrag_OrbitsAzimuthNinetyDegrees_MovesCameraToPositiveX()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(
            camera,
            distanceWorld: 3f,
            orbitRadiansPerPixel: MathF.PI / 2f / 100f
        );
        var mouse = new FakeMouse(deviceId: 1, position: new Vector2(0f, 0f));

        controller.OnMouseDown(mouse, MouseButton.Left);
        // Dragging left (negative X delta) increases azimuth by pi/2 given the sensitivity
        // configured above (AzimuthRadians -= delta.X * OrbitRadiansPerPixel).
        controller.OnMouseMove(mouse, new Vector2(-100f, 0f));

        Assert.Equal(Math.PI / 2.0, controller.AzimuthRadians, 5);
        AssertVector3Equal(new Vector3(3f, 0f, 0f), camera.Transform.Position);
    }

    [Fact]
    public void LeftDrag_OrbitsElevation_ClampsAtMaximum()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(
            camera,
            distanceWorld: 3f,
            maxElevationRadians: 1.0
        );
        var mouse = new FakeMouse(deviceId: 1, position: new Vector2(0f, 0f));

        controller.OnMouseDown(mouse, MouseButton.Left);
        // Dragging up (negative Y delta) raises elevation; push it far past the 1.0 rad cap.
        controller.OnMouseMove(mouse, new Vector2(0f, -100000f));

        Assert.Equal(1.0, controller.ElevationRadians, 9);
    }

    [Fact]
    public void MouseUp_StopsFurtherOrbit()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(camera, distanceWorld: 3f);
        var mouse = new FakeMouse(deviceId: 1, position: new Vector2(0f, 0f));

        controller.OnMouseDown(mouse, MouseButton.Left);
        controller.OnMouseUp(mouse, MouseButton.Left);
        controller.OnMouseMove(mouse, new Vector2(500f, 500f));

        Assert.Equal(0.0, controller.AzimuthRadians);
        Assert.Equal(0.0, controller.ElevationRadians);
    }

    [Fact]
    public void MiddleDrag_PansTargetAndCamera_PreservesDistanceAndAngles()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(camera, distanceWorld: 3f);
        var mouse = new FakeMouse(deviceId: 1, position: new Vector2(0f, 0f));
        var targetBefore = controller.Target;

        controller.OnMouseDown(mouse, MouseButton.Middle);
        controller.OnMouseMove(mouse, new Vector2(40f, 20f));

        Assert.NotEqual(targetBefore, controller.Target);
        Assert.Equal(0.0, controller.AzimuthRadians);
        Assert.Equal(0.0, controller.ElevationRadians);
        Assert.Equal(3f, controller.DistanceWorld);
        // Position stays Target + (0,0,distance) since azimuth/elevation didn't change.
        AssertVector3Equal(controller.Target + new Vector3(0f, 0f, 3f), camera.Transform.Position);
    }

    [Fact]
    public void MiddleDrag_DefaultOrientation_RightDragMovesTargetInNegativeXWorld()
    {
        // At the default identity-rotation orbit (azimuth=elevation=0), camera-right is
        // world +X and camera-up is world +Y, so a pure rightward screen drag should move
        // Target purely along world -X (see OnMouseMove's "grab and drag" comment).
        var camera = NewCamera();
        var controller = new TurntableCameraController(camera, distanceWorld: 3f);
        var mouse = new FakeMouse(deviceId: 1, position: new Vector2(0f, 0f));

        controller.OnMouseDown(mouse, MouseButton.Middle);
        controller.OnMouseMove(mouse, new Vector2(40f, 0f));

        Assert.True(controller.Target.X < 0f);
        Assert.Equal(0f, controller.Target.Y, 5);
        Assert.Equal(0f, controller.Target.Z, 5);
    }

    [Fact]
    public void Scroll_PositiveY_ZoomsInReducingDistance()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(
            camera,
            distanceWorld: 10f,
            zoomFactorPerScrollStep: 0.9f
        );
        var mouse = new FakeMouse(deviceId: 1);

        controller.OnScroll(mouse, new ScrollWheel(0f, 1f));

        Assert.Equal(9f, controller.DistanceWorld, 4);
    }

    [Fact]
    public void Scroll_NegativeY_ZoomsOutIncreasingDistance()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(
            camera,
            distanceWorld: 10f,
            zoomFactorPerScrollStep: 0.9f
        );
        var mouse = new FakeMouse(deviceId: 1);

        controller.OnScroll(mouse, new ScrollWheel(0f, -1f));

        Assert.Equal(10f / 0.9f, controller.DistanceWorld, 4);
    }

    [Fact]
    public void Scroll_ClampsToMinAndMaxDistance()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(
            camera,
            distanceWorld: 1f,
            minDistanceWorld: 0.5f,
            maxDistanceWorld: 2f,
            zoomFactorPerScrollStep: 0.5f
        );
        var mouse = new FakeMouse(deviceId: 1);

        for (var i = 0; i < 10; i++)
            controller.OnScroll(mouse, new ScrollWheel(0f, 1f));
        Assert.Equal(0.5f, controller.DistanceWorld);

        for (var i = 0; i < 10; i++)
            controller.OnScroll(mouse, new ScrollWheel(0f, -1f));
        Assert.Equal(2f, controller.DistanceWorld);
    }

    [Fact]
    public void TwoDevices_TrackIndependentDragState()
    {
        var camera = NewCamera();
        var controller = new TurntableCameraController(camera, distanceWorld: 3f);
        var mouseA = new FakeMouse(deviceId: 1, position: new Vector2(0f, 0f));
        var mouseB = new FakeMouse(deviceId: 2, position: new Vector2(0f, 0f));

        controller.OnMouseDown(mouseA, MouseButton.Left);
        // mouseB never received a MouseDown, so its move must not orbit the camera.
        controller.OnMouseMove(mouseB, new Vector2(100f, 0f));

        Assert.Equal(0.0, controller.AzimuthRadians);

        controller.OnMouseMove(mouseA, new Vector2(100f, 0f));
        Assert.NotEqual(0.0, controller.AzimuthRadians);
    }

    private static void AssertVector3Equal(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 4);
        Assert.Equal(expected.Y, actual.Y, 4);
        Assert.Equal(expected.Z, actual.Z, 4);
    }

    private static void AssertQuaternionEqual(Quaternion expected, Quaternion actual)
    {
        Assert.Equal(expected.X, actual.X, 5);
        Assert.Equal(expected.Y, actual.Y, 5);
        Assert.Equal(expected.Z, actual.Z, 5);
        Assert.Equal(expected.W, actual.W, 5);
    }
}
