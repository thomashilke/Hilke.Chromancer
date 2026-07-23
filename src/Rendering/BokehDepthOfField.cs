using System;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// GL-free reference for the per-pixel math CameraOpticsPass's bokeh depth-of-field stage
/// (<c>assets/shaders/bokeh_depth_of_field.glsl</c>) performs: reconstructing linear
/// (world-unit) depth from OpenGL's non-linear hardware depth buffer, then the standard
/// thin-lens circle-of-confusion formula converted into a screen-space pixel blur radius.
/// The scatter-as-gather spiral blend itself (Dennis Gustafsson, "Bokeh depth of field in a
/// single pass", voxagon.se 2018) needs a neighborhood of texture reads and isn't a pure
/// per-pixel function, so it has no GL-free twin here — only its two building blocks do.
/// </summary>
public static class BokehDepthOfField
{
    /// <summary>Reconstructs linear (world-unit) depth along the view axis from OpenGL's
    /// standard hardware depth-buffer value (window-space [0, 1], via the [-1, 1] NDC z
    /// convention <see cref="CameraMath.CreatePerspectiveGL"/> uses).</summary>
    public static double LinearizeDepth(double hardwareDepth01, double near, double far)
    {
        var ndcZ = hardwareDepth01 * 2.0 - 1.0;
        return (2.0 * near * far) / (far + near - ndcZ * (far - near));
    }

    /// <summary>Thin-lens circle-of-confusion diameter at the sensor/image plane, in
    /// whatever linear unit every parameter shares (world units, in
    /// <see cref="CameraOpticsPass"/>'s actual use) — the standard photographic
    /// $c = \dfrac{A f |S_2 - S_1|}{S_2 (S_1 - f)}$ formula: $A$ = aperture diameter, $f$ =
    /// focal length, $S_1$ = focus distance, $S_2$ = object distance.</summary>
    public static double CircleOfConfusion(
        double focalLength,
        double apertureDiameter,
        double focusDistance,
        double objectDistance
    )
    {
        var denominator = Math.Max(objectDistance * (focusDistance - focalLength), 1e-6);
        return apertureDiameter
            * focalLength
            * Math.Abs(objectDistance - focusDistance)
            / denominator;
    }

    /// <summary>Converts a <see cref="CircleOfConfusion"/> diameter (world units) into a
    /// screen-space blur RADIUS in pixels: the sensor-plane circle is a fraction
    /// <c>circleOfConfusion / sensorHeight</c> of the physical sensor height, which maps to
    /// that same fraction of <paramref name="viewportHeightPixels"/>; halved (diameter to
    /// radius) and capped at <paramref name="maxBlurRadiusPixels"/> (see
    /// <see cref="DepthOfField.MaxBlurRadiusPixels"/>) to bound the gather loop's worst-case
    /// sample count.</summary>
    public static double BlurRadiusPixels(
        double circleOfConfusion,
        double sensorHeight,
        int viewportHeightPixels,
        double maxBlurRadiusPixels
    )
    {
        var pixelsPerWorldUnit = viewportHeightPixels / sensorHeight;
        return Math.Min(0.5 * circleOfConfusion * pixelsPerWorldUnit, maxBlurRadiusPixels);
    }
}
