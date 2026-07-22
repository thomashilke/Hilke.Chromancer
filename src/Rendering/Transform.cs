using System.Numerics;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Plain mutable world placement (position/rotation/scale) for a <see cref="Scene"/> entity
/// or <see cref="Camera"/>. GL-free, no pass logic — matches the repo's "no DI, plain data +
/// events" convention (see <c>Hilke.Chromancer.Assets.Handle&lt;T&gt;</c>).
/// </summary>
public sealed class Transform
{
    public Vector3 Position = Vector3.Zero;
    public Quaternion Rotation = Quaternion.Identity;
    public Vector3 Scale = Vector3.One;

    public Matrix4x4 LocalToWorld =>
        Matrix4x4.CreateScale(Scale)
        * Matrix4x4.CreateFromQuaternion(Rotation)
        * Matrix4x4.CreateTranslation(Position);
}
