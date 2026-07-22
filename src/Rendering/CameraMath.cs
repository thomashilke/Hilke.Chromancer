using System;
using System.Numerics;

namespace Hilke.Chromancer.Rendering;

/// <summary>Shared camera projection math, used by both <see cref="SpectralShadingPass"/>
/// (rasterization) and <see cref="SpectralResolvePass"/> (vignetting/lens field-angle math),
/// so both stay consistent with the same projection.</summary>
internal static class CameraMath
{
    /// <summary>A standard right-handed OpenGL perspective projection (NDC z in [-1, 1]),
    /// built directly rather than via <see cref="Matrix4x4.CreatePerspectiveFieldOfView"/>
    /// because that helper targets the DirectX/Vulkan [0, 1] depth convention, not GL's.</summary>
    public static Matrix4x4 CreatePerspectiveGL(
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
}
