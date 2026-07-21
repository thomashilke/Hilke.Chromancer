using System;
using Silk.NET.OpenGL;

namespace Rendering;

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
