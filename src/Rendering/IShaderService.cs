using Hilke.Chromancer.Assets;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Loads GLSL shader programs by relative path, hot-reload included. The single entry
/// point a render pass or material goes through to obtain the shader it needs — the
/// caller just names the shader; this service owns path resolution, compilation, and the
/// dispose-on-reload bookkeeping every call site used to repeat by hand.
/// </summary>
public interface IShaderService
{
    /// <summary>Loads (or returns the already-loaded) shader at
    /// <paramref name="relativePath"/>, relative to this service's shaders directory.
    /// Repeated calls with the same path return the same <see cref="Handle{T}"/>. The
    /// handle's <see cref="Handle{T}.Value"/> is swapped in place on hot-reload; the
    /// superseded <see cref="GLShaderProgram"/> is disposed automatically.</summary>
    Handle<GLShaderProgram> Load(string relativePath);
}
