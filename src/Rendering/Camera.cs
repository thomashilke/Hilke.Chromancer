using System;
using System.Numerics;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// World placement (a <see cref="Hilke.Chromancer.Rendering.Transform"/>) composed with the lens/sensor optics
/// of a <see cref="ThinLensCamera"/> and the field-of-view/clip-plane parameters needed to
/// build a projection matrix. <see cref="ThinLensCamera"/> stays optics/sensor-only on
/// purpose (see its own doc comment); <see cref="Camera"/> is the seam that adds "where is
/// this camera in the world, and what does it see" on top of that.
/// </summary>
public sealed class Camera
{
    /// <summary>1 world unit = 1 meter, matching the scene's existing scale (a unit-radius
    /// sphere, camera placed a few units away) — the conversion <see cref="NearPlane"/> uses
    /// to turn <see cref="Hilke.Chromancer.Rendering.ThinLensCamera.FocalLengthMm"/> (mm) into world units.</summary>
    private const double MillimetersPerWorldUnit = 1000.0;

    public Transform Transform { get; set; } = new();
    public ThinLensCamera Lens { get; set; }

    /// <summary>Vertical field of view, deduced from the lens — see <see
    /// cref="Hilke.Chromancer.Rendering.ThinLensCamera.FieldOfViewYRadians"/>. Not independently settable:
    /// it's a property of the optics, not a free camera-level knob (changing it means
    /// changing the lens/sensor, i.e. <see cref="Lens"/>).</summary>
    public float FieldOfViewYRadians => (float)Lens.FieldOfViewYRadians;

    /// <summary>Near clip plane, taken to be the physical plane the lens/aperture itself
    /// sits at: the eye is placed at the sensor (per <see cref="Hilke.Chromancer.Rendering.ThinLensCamera"/>'s
    /// "sensor sits at the lens's focal plane" model), so the lens is exactly <see
    /// cref="Hilke.Chromancer.Rendering.ThinLensCamera.FocalLengthMm"/> away — converted from mm to world
    /// units. A genuinely optics-derived value instead of an arbitrary rendering constant.
    /// Not independently settable, for the same reason as <see cref="FieldOfViewYRadians"/>.
    /// </summary>
    public float NearPlane => (float)(Lens.FocalLengthMm / MillimetersPerWorldUnit);

    public float FarPlane { get; set; } = 100f;

    public Camera(ThinLensCamera lens) => Lens = lens;

    /// <summary>A reasonable default camera, requiring nothing from a live
    /// <see cref="Renderer"/> to construct — a 50mm f/2.8 lens on N-BK7 glass, mild sensor
    /// grain, ACES tone mapping — the same starting point every caller gets before tuning
    /// <see cref="Transform"/>/<see cref="Lens"/> for their own scene. <see cref="Camera"/>
    /// is plain GL-free data (like <see cref="Hilke.Chromancer.Rendering.Transform"/>), so
    /// nothing here — not even a live GL context — is required to build one; ownership is
    /// the caller's from the moment this returns (there is no <c>Renderer.Camera</c>). Pass
    /// the result into <see cref="View"/>'s constructor, and mutate it directly or via a
    /// <see cref="TurntableCameraController"/>.</summary>
    public static Camera CreateDefault() =>
        new(
            new ThinLensCamera(
                focalLengthMm: 50.0,
                fNumber: 2.8,
                dispersion: SellmeierGlass.NBk7,
                sensorNoiseAmount: 0.01,
                toneMapper: ToneMapOperator.Aces
            )
        );

    /// <summary>Converts a lens/sensor specification in millimeters (e.g. <see
    /// cref="Hilke.Chromancer.Rendering.ThinLensCamera.ApertureDiameterMm"/>, <see
    /// cref="Hilke.Chromancer.Rendering.DepthOfField.FocusDistanceMm"/>) into this camera's
    /// world-unit scale — the same mm-per-world-unit ratio <see cref="NearPlane"/> already
    /// applies to <see cref="Hilke.Chromancer.Rendering.ThinLensCamera.FocalLengthMm"/>.
    /// Used by <see cref="CameraOpticsPass"/>'s bokeh stage, whose circle-of-confusion math
    /// needs every length in the same unit as the depth buffer's reconstructed linear
    /// (world-unit) distance.</summary>
    public float MillimetersToWorldUnits(double millimeters) =>
        (float)(millimeters / MillimetersPerWorldUnit);

    /// <summary>Inverse of <see cref="MillimetersToWorldUnits"/> — converts a world-unit
    /// distance (e.g. a scene's camera-to-subject distance) into millimeters, for
    /// constructing a <see cref="Hilke.Chromancer.Rendering.DepthOfField"/> focused on a
    /// point at a known world-space distance.</summary>
    public double WorldUnitsToMillimeters(float worldUnits) => worldUnits * MillimetersPerWorldUnit;

    public Matrix4x4 ViewMatrix() =>
        Matrix4x4.CreateLookAt(
            Transform.Position,
            Transform.Position + Vector3.Transform(-Vector3.UnitZ, Transform.Rotation),
            Vector3.Transform(Vector3.UnitY, Transform.Rotation)
        );

    public Matrix4x4 ProjectionMatrix(float aspect) =>
        CameraMath.CreatePerspectiveGL(FieldOfViewYRadians, aspect, NearPlane, FarPlane);
}
