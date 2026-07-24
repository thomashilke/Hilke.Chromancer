using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.Input;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Classic "turntable" orbit camera: drives a <see cref="Camera"/>'s <see
/// cref="Rendering.Transform"/> from mouse input alone, the same three gestures every DCC
/// viewport (Blender/Maya/etc.) uses -- <see cref="MouseButton.Left"/>-drag orbits around
/// <see cref="Target"/>, <see cref="MouseButton.Right"/>-drag pans <see cref="Target"/> in
/// the view plane, and the scroll wheel dollies <see cref="DistanceWorld"/> in/out.
///
/// Purely event-driven (matches the repo's "no DI, plain data + events" convention -- see
/// <c>Program</c>'s <c>dev.MouseDown += ...</c> wiring): callers subscribe this
/// controller's <see cref="OnMouseDown"/>/<see cref="OnMouseUp"/>/<see
/// cref="OnMouseMove"/>/<see cref="OnScroll"/> directly to an <see cref="IMouse"/>'s
/// matching events, one or many devices at once -- drag state is tracked per <see
/// cref="IMouse"/> instance (reference identity), so two mice can each hold an
/// independent gesture.
///
/// The camera's placement is always *derived* from spherical coordinates around <see
/// cref="Target"/> (<see cref="AzimuthRadians"/>/<see cref="ElevationRadians"/>/<see
/// cref="DistanceWorld"/>) rather than accumulated incrementally on the <see
/// cref="Rendering.Transform"/> itself -- the same "recompute from canonical state" shape
/// <see cref="AtmosphereSunController"/> uses for <see
/// cref="AtmosphereSunController.SunDirectionWorld"/>, and it reuses that type's <see
/// cref="AtmosphereSunController.DirectionFromElevationAzimuth"/> for the angle-to-direction
/// math so both stay consistent.
/// </summary>
public sealed class TurntableCameraController
{
    /// <summary>Elevation is clamped shy of the poles by default for the same reason as
    /// <c>Program</c>'s arrow-key sun control: azimuth becomes degenerate exactly at the
    /// pole, so a held drag would keep accumulating an azimuth the orbit can no longer
    /// express.</summary>
    public const double DefaultMaxElevationRadians = 1.55; // ~88.8 deg

    private const float DefaultOrbitRadiansPerPixel = 0.01f;
    private const float DefaultPanWorldUnitsPerPixel = 0.0025f;
    private const float DefaultZoomFactorPerScrollStep = 0.9f;

    private readonly Camera _camera;
    private readonly Dictionary<IMouse, DeviceDragState> _deviceStates = new();

    /// <summary>World-space point the camera orbits around and looks at. Mutable directly
    /// (e.g. to recenter on a newly selected object) or via a <see
    /// cref="MouseButton.Middle"/>-drag pan.</summary>
    public Vector3 Target { get; set; }

    public float DistanceWorld { get; private set; }
    public double AzimuthRadians { get; private set; }
    public double ElevationRadians { get; private set; }

    public float MinDistanceWorld { get; }
    public float MaxDistanceWorld { get; }
    public double MinElevationRadians { get; }
    public double MaxElevationRadians { get; }

    /// <summary>Orbit sensitivity: radians of azimuth/elevation per pixel of drag.</summary>
    public float OrbitRadiansPerPixel { get; set; } = DefaultOrbitRadiansPerPixel;

    /// <summary>Pan sensitivity: world units per pixel of drag *at one world unit of <see
    /// cref="DistanceWorld"/>* -- actual pan speed scales with <see cref="DistanceWorld"/>
    /// so a pixel of drag keeps moving the same point under the cursor regardless of
    /// zoom.</summary>
    public float PanWorldUnitsPerPixel { get; set; } = DefaultPanWorldUnitsPerPixel;

    /// <summary>Multiplicative zoom step per unit of <see cref="ScrollWheel.Y"/> -- e.g.
    /// the default 0.9 shrinks <see cref="DistanceWorld"/> 10% per scroll-forward unit, so
    /// zoom feels proportional (a constant relative step) rather than a fixed linear-per-
    /// unit dolly. Assumes the platform's usual convention of positive <see
    /// cref="ScrollWheel.Y"/> for "scroll up/away", which this controller reads as "zoom
    /// in" (distance shrinks).</summary>
    public float ZoomFactorPerScrollStep { get; set; } = DefaultZoomFactorPerScrollStep;

    /// <param name="camera">The camera driven by this controller. Its <see
    /// cref="Rendering.Transform"/> is overwritten immediately (constructor) and on every
    /// subsequent orbit/pan/zoom gesture.</param>
    /// <param name="target">Initial <see cref="Target"/>; defaults to the world origin.</param>
    /// <param name="minElevationRadians">Defaults to <c>-<see
    /// cref="DefaultMaxElevationRadians"/></c>.</param>
    /// <param name="maxElevationRadians">Defaults to <see
    /// cref="DefaultMaxElevationRadians"/>.</param>
    public TurntableCameraController(
        Camera camera,
        Vector3? target = null,
        float distanceWorld = 3f,
        double azimuthRadians = 0.0,
        double elevationRadians = 0.0,
        float minDistanceWorld = 0.1f,
        float maxDistanceWorld = 1000f,
        double? minElevationRadians = null,
        double? maxElevationRadians = null,
        float orbitRadiansPerPixel = DefaultOrbitRadiansPerPixel,
        float panWorldUnitsPerPixel = DefaultPanWorldUnitsPerPixel,
        float zoomFactorPerScrollStep = DefaultZoomFactorPerScrollStep
    )
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (minDistanceWorld <= 0f)
            throw new ArgumentOutOfRangeException(
                nameof(minDistanceWorld),
                "minDistanceWorld must be positive."
            );
        if (maxDistanceWorld < minDistanceWorld)
            throw new ArgumentOutOfRangeException(
                nameof(maxDistanceWorld),
                "maxDistanceWorld must be >= minDistanceWorld."
            );

        _camera = camera;
        Target = target ?? Vector3.Zero;
        MinDistanceWorld = minDistanceWorld;
        MaxDistanceWorld = maxDistanceWorld;
        MinElevationRadians = minElevationRadians ?? -DefaultMaxElevationRadians;
        MaxElevationRadians = maxElevationRadians ?? DefaultMaxElevationRadians;
        if (MinElevationRadians > MaxElevationRadians)
            throw new ArgumentOutOfRangeException(
                nameof(minElevationRadians),
                "minElevationRadians must be <= maxElevationRadians."
            );

        OrbitRadiansPerPixel = orbitRadiansPerPixel;
        PanWorldUnitsPerPixel = panWorldUnitsPerPixel;
        ZoomFactorPerScrollStep = zoomFactorPerScrollStep;

        DistanceWorld = Math.Clamp(distanceWorld, MinDistanceWorld, MaxDistanceWorld);
        AzimuthRadians = azimuthRadians;
        ElevationRadians = Math.Clamp(elevationRadians, MinElevationRadians, MaxElevationRadians);

        ApplyToCamera();
    }

    /// <summary>Subscribe directly to an <see cref="IMouse"/>'s <c>MouseDown</c> event.
    /// Anchors this device's drag origin at <see cref="IMouse.Position"/> and, for <see
    /// cref="MouseButton.Left"/>/<see cref="MouseButton.Right"/>, arms orbit/pan for the
    /// matching <see cref="OnMouseMove"/> calls that follow.</summary>
    public void OnMouseDown(IMouse mouse, MouseButton button)
    {
        var state = GetOrCreateState(mouse);
        state.LastPosition = mouse.Position;

        if (button == MouseButton.Left)
            state.Orbiting = true;
        else if (button == MouseButton.Right)
            state.Panning = true;
    }

    /// <summary>Subscribe directly to an <see cref="IMouse"/>'s <c>MouseUp</c> event.
    /// Disarms orbit/pan for this device; a device with no prior <see cref="OnMouseDown"/>
    /// is a no-op.</summary>
    public void OnMouseUp(IMouse mouse, MouseButton button)
    {
        if (!_deviceStates.TryGetValue(mouse, out var state))
            return;

        if (button == MouseButton.Left)
            state.Orbiting = false;
        else if (button == MouseButton.Right)
            state.Panning = false;
    }

    /// <summary>Subscribe directly to an <see cref="IMouse"/>'s <c>MouseMove</c> event.
    /// Always tracks this device's last position (so a drag that starts later gets a
    /// correct first-frame delta instead of jumping from a stale/zero position); only
    /// updates the camera while <see cref="OnMouseDown"/> has armed orbit and/or pan for
    /// this device.</summary>
    public void OnMouseMove(IMouse mouse, Vector2 position)
    {
        var state = GetOrCreateState(mouse);
        var delta = position - state.LastPosition;
        state.LastPosition = position;

        if (delta == Vector2.Zero || (!state.Orbiting && !state.Panning))
            return;

        if (state.Orbiting)
        {
            // Screen X grows rightward; dragging right spins the view rightward, i.e.
            // *decreases* azimuth (DirectionFromElevationAzimuth's azimuth =
            // atan2(direction.X, direction.Z), so a smaller azimuth swings the camera
            // toward +Z) -- matches every turntable DCC's "drag right, orbit right" feel.
            AzimuthRadians -= delta.X * OrbitRadiansPerPixel;
            // Screen Y grows downward; dragging down raises elevation (the camera orbits
            // upward, looking down at the scene more), dragging up lowers it.
            ElevationRadians = Math.Clamp(
                ElevationRadians + delta.Y * OrbitRadiansPerPixel,
                MinElevationRadians,
                MaxElevationRadians
            );
        }

        if (state.Panning)
        {
            // "Grab and drag": dragging right/down should slide the world right/down under
            // the cursor, which means Target (and the camera with it) moves left/up in
            // view space -- opposite the screen-space drag. Scaled by DistanceWorld so a
            // pixel of drag keeps moving the same point under the cursor at any zoom.
            var right = Vector3.Transform(Vector3.UnitX, _camera.Transform.Rotation);
            var up = Vector3.Transform(Vector3.UnitY, _camera.Transform.Rotation);
            var panScale = PanWorldUnitsPerPixel * DistanceWorld;
            Target -= right * (delta.X * panScale);
            Target += up * (delta.Y * panScale);
        }

        ApplyToCamera();
    }

    /// <summary>Subscribe directly to an <see cref="IMouse"/>'s <c>Scroll</c> event. Dollies
    /// <see cref="DistanceWorld"/> by <see cref="ZoomFactorPerScrollStep"/> raised to <see
    /// cref="ScrollWheel.Y"/>, clamped to <see cref="MinDistanceWorld"/>/<see
    /// cref="MaxDistanceWorld"/>.</summary>
    public void OnScroll(IMouse mouse, ScrollWheel wheel)
    {
        if (wheel.Y == 0f)
            return;

        DistanceWorld = Math.Clamp(
            DistanceWorld * MathF.Pow(ZoomFactorPerScrollStep, wheel.Y),
            MinDistanceWorld,
            MaxDistanceWorld
        );
        ApplyToCamera();
    }

    private DeviceDragState GetOrCreateState(IMouse mouse)
    {
        if (!_deviceStates.TryGetValue(mouse, out var state))
        {
            state = new DeviceDragState();
            _deviceStates[mouse] = state;
        }

        return state;
    }

    /// <summary>Recomputes <see cref="Camera.Transform"/> from the current spherical state
    /// (<see cref="Target"/>/<see cref="AzimuthRadians"/>/<see
    /// cref="ElevationRadians"/>/<see cref="DistanceWorld"/>) -- called after every
    /// constructor/gesture that changes one of them.</summary>
    private void ApplyToCamera()
    {
        var direction = AtmosphereSunController.DirectionFromElevationAzimuth(
            ElevationRadians,
            AzimuthRadians
        );
        var position = Target + direction * DistanceWorld;
        _camera.Transform.Position = position;
        _camera.Transform.Rotation = LookRotation(Target - position, Vector3.UnitY);
    }

    /// <summary>Builds the world-space rotation that points local -Z at <paramref
    /// name="forward"/> and local +Y toward <paramref name="up"/> -- the inverse of what
    /// <see cref="Camera.ViewMatrix"/> reads back out of a <see
    /// cref="Rendering.Transform.Rotation"/> (that method requires
    /// <c>Transform(-UnitZ, Rotation) == forward</c>). <paramref name="up"/> need not be
    /// exactly orthogonal to <paramref name="forward"/> -- it's re-orthogonalized via cross
    /// products, the standard look-at basis construction.</summary>
    private static Quaternion LookRotation(Vector3 forward, Vector3 up)
    {
        forward = Vector3.Normalize(forward);
        var right = Vector3.Normalize(Vector3.Cross(forward, up));
        var correctedUp = Vector3.Cross(right, forward);
        // Row-vector basis (System.Numerics.Matrix4x4's convention, matching
        // Matrix4x4.CreateFromQuaternion): row 1/2/3 are where local X/Y/Z map to in world
        // space. Local -Z must map to `forward`, so local +Z maps to -forward.
        var rotationMatrix = new Matrix4x4(
            right.X,
            right.Y,
            right.Z,
            0f,
            correctedUp.X,
            correctedUp.Y,
            correctedUp.Z,
            0f,
            -forward.X,
            -forward.Y,
            -forward.Z,
            0f,
            0f,
            0f,
            0f,
            1f
        );
        return Quaternion.CreateFromRotationMatrix(rotationMatrix);
    }

    private sealed class DeviceDragState
    {
        public Vector2 LastPosition;
        public bool Orbiting;
        public bool Panning;
    }
}
