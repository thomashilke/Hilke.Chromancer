using System;
using System.Numerics;

namespace Hilke.Chromancer.Assets;

/// <summary>
/// Direction &lt;-&gt; equirectangular-UV mapping shared by the CPU-side environment-map
/// convolutions (<see cref="EnvironmentIrradianceMap"/>, <see cref="EnvironmentSpecularPrefilter"/>)
/// and, ported by hand into GLSL (no <c>#include</c> mechanism here — the same duplication
/// <c>ggxD</c>/<c>ggxG1</c> already accept), both fragment shaders that sample the resulting
/// textures. Y-up, matching <see cref="Hilke.Chromancer.Rendering.Camera.ViewMatrix"/>'s
/// <see cref="Vector3.UnitY"/> up / <c>-Vector3.UnitZ</c> forward convention: <c>u=0.5,v=0.5</c>
/// faces <c>(0,0,-1)</c>; <c>v=0</c> is the +Y pole.
/// </summary>
public static class EquirectangularMapping
{
    public static (double U, double V) DirectionToUv(Vector3 direction)
    {
        var d = Vector3.Normalize(direction);
        var u = Math.Atan2(d.X, -d.Z) / (2.0 * Math.PI) + 0.5;
        var v = Math.Acos(Math.Clamp(d.Y, -1.0, 1.0)) / Math.PI;
        return (u, v);
    }

    public static Vector3 UvToDirection(double u, double v)
    {
        var phi = (u - 0.5) * 2.0 * Math.PI;
        var theta = v * Math.PI; // 0 at the +Y pole, pi at the -Y pole
        var sinTheta = Math.Sin(theta);
        return new Vector3(
            (float)(sinTheta * Math.Sin(phi)),
            (float)Math.Cos(theta),
            (float)(-sinTheta * Math.Cos(phi))
        );
    }
}
