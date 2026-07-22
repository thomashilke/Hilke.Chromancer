namespace Hilke.Chromancer.Rendering;

/// <summary>
/// A pixel rectangle within render target 0 (the default framebuffer). Not tied to the window
/// size — this is what makes multiple <c>View</c>s (e.g. a future split view or
/// picture-in-picture) representable later without redesigning <c>View</c>.
/// </summary>
public readonly record struct Viewport(int X, int Y, int Width, int Height);
