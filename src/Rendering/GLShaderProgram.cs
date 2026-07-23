using System;
using System.Numerics;
using Hilke.Chromancer.Spectral;
using Silk.NET.OpenGL;

namespace Hilke.Chromancer.Rendering;

/// <summary>
/// Thin RAII wrapper over a linked OpenGL shader program. Owns exactly one GL program name
/// and deletes it deterministically on <see cref="Dispose"/>. Compilation is synchronous
/// and throws with the GL info log on failure — hot-reload's "keep the last-good program on
/// a failed recompile" behavior (a later step) is the caller's responsibility, built on top
/// of this throwing instead of silently returning a broken program.
/// </summary>
public sealed class GLShaderProgram : IDisposable
{
    private readonly GL _gl;
    private uint _handle;
    private bool _disposed;

    public uint Handle => _handle;

    private GLShaderProgram(GL gl, uint handle)
    {
        _gl = gl;
        _handle = handle;
    }

    /// <summary>Compiles and links a vertex+fragment program. Throws
    /// <see cref="InvalidOperationException"/> with the GL info log if either stage fails
    /// to compile or the program fails to link.</summary>
    public static GLShaderProgram Compile(GL gl, string vertexSource, string fragmentSource)
    {
        ArgumentNullException.ThrowIfNull(gl);

        var vertex = CompileStage(gl, ShaderType.VertexShader, vertexSource);
        uint fragment;
        try
        {
            fragment = CompileStage(gl, ShaderType.FragmentShader, fragmentSource);
        }
        catch
        {
            gl.DeleteShader(vertex);
            throw;
        }

        var program = gl.CreateProgram();
        gl.AttachShader(program, vertex);
        gl.AttachShader(program, fragment);
        gl.LinkProgram(program);

        gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linkStatus);

        gl.DetachShader(program, vertex);
        gl.DetachShader(program, fragment);
        gl.DeleteShader(vertex);
        gl.DeleteShader(fragment);

        if (linkStatus == 0)
        {
            var log = gl.GetProgramInfoLog(program);
            gl.DeleteProgram(program);
            throw new InvalidOperationException($"Shader program link failed: {log}");
        }
        return new GLShaderProgram(gl, program);
    }

    /// <summary>Compiles and links a single-stage compute program — used by
    /// <see cref="AtmosphereGpuBaker"/> to reimplement <c>Spectral.ClearSkyAtmosphere</c>'s
    /// ray march on the GPU. Not routed through <see cref="IShaderService"/>'s
    /// vertex+fragment hot-reload split (see <c>Assets.GlslShaderSource</c>): a compute-only
    /// source file has no stages to split, and this baker only ever compiles it once at
    /// startup, not on every asset-watcher change.</summary>
    public static GLShaderProgram CompileCompute(GL gl, string computeSource)
    {
        ArgumentNullException.ThrowIfNull(gl);

        var compute = CompileStage(gl, ShaderType.ComputeShader, computeSource);
        var program = gl.CreateProgram();
        gl.AttachShader(program, compute);
        gl.LinkProgram(program);

        gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out var linkStatus);

        gl.DetachShader(program, compute);
        gl.DeleteShader(compute);

        if (linkStatus == 0)
        {
            var log = gl.GetProgramInfoLog(program);
            gl.DeleteProgram(program);
            throw new InvalidOperationException($"Compute shader program link failed: {log}");
        }

        return new GLShaderProgram(gl, program);
    }

    /// <summary>Binds this (compute) program and dispatches <paramref name="groupsX"/> x
    /// <paramref name="groupsY"/> x <paramref name="groupsZ"/> work groups, then issues a
    /// memory barrier covering both shader image stores (<c>imageStore</c>, e.g. this
    /// dispatch's own output) and subsequent texture fetches (<c>texture()</c>, e.g. a
    /// later dispatch sampling this one's output as a LUT) — every
    /// <see cref="AtmosphereGpuBaker"/> dispatch depends on a previous one's writes being
    /// visible, so the barrier is unconditional here rather than left to each call site to
    /// remember.</summary>
    public void Dispatch(uint groupsX, uint groupsY, uint groupsZ)
    {
        ThrowIfDisposed();
        Use();
        _gl.DispatchCompute(groupsX, groupsY, groupsZ);
        _gl.MemoryBarrier(
            MemoryBarrierMask.ShaderImageAccessBarrierBitExt
                | MemoryBarrierMask.TextureFetchBarrierBitExt
        );
    }

    private static uint CompileStage(GL gl, ShaderType type, string source)
    {
        var shader = gl.CreateShader(type);
        gl.ShaderSource(shader, source);
        gl.CompileShader(shader);
        gl.GetShader(shader, ShaderParameterName.CompileStatus, out var status);

        if (status == 0)
        {
            var log = gl.GetShaderInfoLog(shader);
            gl.DeleteShader(shader);
            throw new InvalidOperationException($"{type} compilation failed: {log}");
        }

        return shader;
    }

    public void Use()
    {
        ThrowIfDisposed();
        _gl.UseProgram(_handle);
    }

    /// <summary>Looks up a uniform's location by name. Returns -1 (silently, matching GL's
    /// own convention) if the currently linked program has no active uniform of that name
    /// — e.g. the compiler optimized it out because nothing in the shader reads it.</summary>
    public int GetUniformLocation(string name)
    {
        ThrowIfDisposed();
        return _gl.GetUniformLocation(_handle, name);
    }

    public void SetUniform(string name, int value)
    {
        ThrowIfDisposed();
        _gl.Uniform1(GetUniformLocation(name), value);
    }

    /// <summary>Uploads a GLSL <c>bool</c> uniform — GL has no native bool uniform type,
    /// so this is encoded as the conventional 0/1 <c>int</c>.</summary>
    public void SetUniform(string name, bool value) => SetUniform(name, value ? 1 : 0);

    public void SetUniform(string name, float value)
    {
        ThrowIfDisposed();
        _gl.Uniform1(GetUniformLocation(name), value);
    }

    public void SetUniform(string name, Vector3 value)
    {
        ThrowIfDisposed();
        _gl.Uniform3(GetUniformLocation(name), value);
    }

    /// <summary>Uploads a <c>float[N]</c> array uniform (e.g. one sample per spectral
    /// band) in one call.</summary>
    public void SetUniform(string name, ReadOnlySpan<float> values)
    {
        ThrowIfDisposed();
        _gl.Uniform1(GetUniformLocation(name), values);
    }

    /// <summary>Uploads a <see cref="SpectralDistribution"/> (e.g. a material's per-band
    /// reflectance, or a light's illuminant) as a <c>float[N]</c> array uniform —
    /// the double-to-float narrowing every material/pass needs when handing the spectral
    /// core's double-precision samples to a GLSL array uniform, centralized here instead
    /// of duplicated per call site.</summary>
    public void SetUniform(string name, SpectralDistribution distribution)
    {
        Span<float> values = stackalloc float[distribution.Count];
        for (var i = 0; i < values.Length; i++)
            values[i] = (float)distribution[i];
        SetUniform(name, values);
    }

    /// <summary>Uploads a 4x4 matrix built from row-vector-convention libraries (e.g.
    /// <see cref="System.Numerics.Matrix4x4"/>, where a point transforms as
    /// <c>p' = p * M</c> and composing <c>A * B</c> applies <c>A</c> then <c>B</c>).
    ///
    /// GLSL's <c>mat4</c> is column-vector: <c>p' = CM * p</c>. For that to reproduce the
    /// identical transform when <c>p</c> is read as a column vector, <c>CM</c> must be
    /// <c>M</c>'s transpose (see the derivation in <c>SpectralShadingPass</c>): then
    /// <c>CM * p_col = (p_row * M)^T</c>, i.e. the same numbers as <c>p'</c>, just shaped
    /// as a column. With <c>transpose = false</c> GL decodes column <c>c</c> of <c>CM</c>
    /// from <c>values[4c .. 4c+3]</c>; since <c>CM = M^T</c>, column <c>c</c> of
    /// <c>CM</c> is row <c>c</c> of <c>M</c> — so <paramref name="matrix"/>'s fields are
    /// uploaded in plain row-major traversal order, which is what buys the transpose "for
    /// free" without needing (and without relying on driver support for) the GL
    /// <c>transpose = true</c> flag.</summary>
    public void SetUniform(string name, in Matrix4x4 matrix)
    {
        ThrowIfDisposed();
        Span<float> values = stackalloc float[16]
        {
            matrix.M11,
            matrix.M12,
            matrix.M13,
            matrix.M14,
            matrix.M21,
            matrix.M22,
            matrix.M23,
            matrix.M24,
            matrix.M31,
            matrix.M32,
            matrix.M33,
            matrix.M34,
            matrix.M41,
            matrix.M42,
            matrix.M43,
            matrix.M44,
        };
        _gl.UniformMatrix4(GetUniformLocation(name), false, values);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(GLShaderProgram));
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _gl.DeleteProgram(_handle);
        _handle = 0;
        _disposed = true;
    }
}
