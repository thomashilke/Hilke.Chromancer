# Repository Guidelines

## Project Overview

Chromancer is a small C#/.NET 10 linux desktop application which purpose
is to experiment with navigation and manipulation of 3D scenes with
different input types, such as a regular mouse, a touchpad, or more ex
otic input systems such as 3D mouses, gamepads, etc.  It opens a
window (via [Silk.NET](https://github.com/dotnet/Silk.NET)) and layers
a **custom Linux XInput2 (X11) input backend** on top of it,
implemented from scratch via raw P/Invoke bindings to
`libX11`/`libXi`. It exists to access the physical device which
generated the input event. SDL's own input abstraction doesn't expose
this information directly. It is a prototype/demo, not a shipped
product. The rendering infrastructure uses OpenGL 4.6, accessed
through Silk's bindings.

## Tool Selection & Strategy
- NEVER manually rewrite or regenerate `.sln`, `.slnx`, or `.csproj` files to manage dependencies or projects. 
- ALWAYS leverage native platform CLI tools via the bash environment tool when available.
- For C# / .NET project management, strictly use:
  * `dotnet new <template>` to initialize components.
  * `dotnet sln add <path>` to bind projects.
  * `dotnet add reference <path>` to chain internal dependencies.
- For moving and restructuring physical files, default to using standard system binaries like `mv`, `cp`, and `mkdir -p` instead of reading a file and printing it fresh into a new path.
- Upon finishing an implementation task, format the code with `dotnet csharpier format` on created and modified files.

## Architecture & Data Flow

```
Program.cs (Main)
  → registers SDL input platform (Silk.NET.Input.Sdl)
  → builds a RenderPipeline([ClearScreenPass])
  → RenderHost(options, pipeline)     (src/Rendering)
       → registers/uses SDL windowing platform, creates the IWindow (800x600)
       → Window.Load  → creates the GL context (Window.CreateOpenGL()) → fires RenderHost.Loaded
       → Window.Render → builds a RenderPassContext(gl, width, height, dt) → Pipeline.Execute(context)
  → RenderHost.Loaded: OnLoad builds XInput2InputContext(renderHost.Window)
       → InitializeXInput2()        (XIQueryVersion — verify XInput2 extension present)
       → InitializeXInputExtension() (XQueryExtension "XInputExtension" — resolve opcode)
       → EnumerateDevices()          (XIQueryDevice → wraps each device in XInput2Mouse / XInput2Keyboard)
       → SelectEvents / SelectXIEvents (XISelectInput / XISelectEvents on the window's native X11 handle)
  → subscribes to _input.Mice[*].Scroll/MouseDown/MouseMove and _input.Keyboards[*].KeyDown
  → renderHost.Window.Update += _input.PollEvents   (drains the X11 event queue every frame)
       → XPending/XNextEvent → filter XInput2 generic events (XGenericEventCookie)
       → XGetEventData → unsafe cast payload to XIDeviceEvent*
       → HandleMouseEvent / HandleKeyboardEvent → raise Silk.NET IMouse/IKeyboard events
       → handlers in Program.cs print to Console
  → renderHost.Run() blocks until the window closes, then renderHost.Dispose()
```

Key point: `XInput2InputContext` implements Silk.NET's `IInputContext`
(`IMouse`/`IKeyboard`), so the app-facing API looks like a normal
Silk.NET input backend even though every event is pumped by hand from
raw Xlib/XInput2 calls, bypassing SDL's own input handling entirely
once initialized. `RenderHost` is the only thing that touches window
creation/GL context creation — `Program.cs` never calls
`Window.Create`/`window.CreateOpenGL()` directly, and no other project
depends on `Silk.NET.OpenGL` except `Rendering`.

## Key Directories

- `src/App/` — the executable entry point (`Program.cs`) and top-level
  orchestration only; the XInput2 input backend, spectral core, asset
  system, and rendering core each live in their own referenced
  library project (see below).
- `src/XInput2Input/` — custom Linux/X11 XInput2 input backend
  (`IInputContext`/`IMouse`/`IKeyboard` over raw `libX11`/`libXi`
  P/Invoke).
- `src/Spectral/` — physically-based spectral rendering core: unit
  types (`Radiance`, `Irradiance`, `RadiantFlux`, `SpectralDistribution`),
  wavelength sampling (`SpectralRange`), CIE 1931 color-matching
  functions + XYZ integration, complex IOR, and Fresnel equations.
  Namespace `Hilke.Chromancer.Spectral`.
- `src/Assets/` — hot-reload asset core: `AssetManager` (debounced
  watch → reload → notify pipeline), `Handle<T>` stable indirection,
  `IAssetImporter<T>`, a real `DirectoryWatcher` over
  `FileSystemWatcher`, and a trivial `TextAssetImporter` proving the
  pipeline end-to-end. Namespace `Hilke.Chromancer.Assets`.
- `src/Rendering/` — rendering bootstrap: `RenderHost` (window + GL
  context ownership, replaces what used to be inline in `Program.cs`),
  `RenderPipeline`/`IRenderPass`/`RenderPassContext` (ordered pass
  list with inter-pass data handoff, no render-graph scheduler), and
  GL resource wrappers (`GLBuffer`, `GLTexture`, `GLShaderProgram`)
  with deterministic `IDisposable` cleanup. Namespace `Hilke.Chromancer.Rendering`.
- `tests/Spectral.Tests/`, `tests/Assets.Tests/`, `tests/Rendering.Tests/`
  — xUnit test projects, one per library, mirroring the `src/` project
  they cover.
- `Chromancer.slnx` (repo root) — modern XML solution file, `/src/` and
  `/tests/` solution folders.

## Development Commands

Standard `dotnet` CLI only — no custom scripts exist anywhere in the
repo.

```bash
dotnet build Chromancer.slnx          # build the solution
dotnet run --project src/App       # run the app (opens an SDL window; requires an X11 display)
dotnet build src/App/App.csproj    # build just the App project directly
dotnet test Chromancer.slnx           # run the test suite (Spectral.Tests, Assets.Tests, Rendering.Tests)
```

There is no lint/format command configured (no `.editorconfig`, no
analyzers/StyleCop referenced in `App.csproj`).

## Code Conventions & Common Patterns

- **Namespaces** — The entire project lives under the `Hilke.Chromancer` root namespace, with each project further namespaced by name (e.g. `Hilke.Chromancer.Rendering`).
- **PascalCase** for types/methods/public members; `_camelCase` for
  private fields (e.g. `_xiOpcode`, `_mouseById`), matching standard
  C# style.
- **P/Invoke boundary is centralized** in `src/XInput2Input/Bindings.cs` — all
  `[DllImport("libX11")]` / `[DllImport("libXi")]` externs live there
  only.  Add new native calls to this file, not ad hoc in other
  classes.
- **Interop structs** (`XEvent`, `XGenericEventCookie`,
  `XIDeviceEvent`, `XIDeviceInfo`, `XIEventMask`) use `[StructLayout]`
  and mirror C struct layouts one-to-one; constants live in dedicated
  int-constant classes (`XI.cs`, `XIEvent.cs`); bitmask helpers are
  isolated in `XIEventMaskHelpers.cs`.
- **`unsafe`/pointer code is expected** for event payload casts (e.g.
  `HandleXIEvent`, `HandleMouseEvent`/`HandleKeyboardEvent` cast raw
  cookie data to `XIDeviceEvent*`) — `AllowUnsafeBlocks` is enabled
  project-wide specifically for this.
- **Devices keyed by int ID**: `Dictionary<int, XInput2Mouse>` /
  `Dictionary<int, XInput2Keyboard>` map XInput2 device IDs to wrapper
  instances; `IReadOnlyList<IMouse>`/`IReadOnlyList<IKeyboard>` expose
  them publicly (`XInput2InputContext.Mice` / `.Keyboards`).
- **Event-driven, not DI** — no dependency-injection container;
  objects are constructed directly (`new XInput2InputContext(window)`)
  and wired via C# `event`/delegate subscriptions (`dev.MouseDown +=
  OnMouseDown`, etc.).  Follow this pattern for new input handling
  rather than introducing a DI framework.
- **Error handling is minimal/prototype-grade**: some interface
  members are intentionally unimplemented (`Handle => throw new
  NotImplementedException()` in `XInput2InputContext`); native call
  results are largely unchecked.  Don't assume production-grade error
  handling elsewhere in the codebase.
- **`ImplicitUsings` is disabled** — every file must have explicit
  `using` directives (see the top of each `.cs` file).

## Important Files

- `src/App/Program.cs` — entry point (`Main`), assembles the
  `RenderPipeline` and `RenderHost`, wires input/event handlers, all
  `Console.WriteLine` demo output. No longer touches `Window.Create`
  or GL context creation directly — that's `Rendering`'s job.
- `src/XInput2Input/XInput2InputContext.cs` — core input context: X11
  display setup, device enumeration, event selection, and the
  per-frame event pump (`PollEvents`).
- `src/XInput2Input/Bindings.cs` — all native `libX11`/`libXi`
  P/Invoke declarations.
- `src/XInput2Input/XInput2Mouse.cs`, `XInput2Keyboard.cs` — Silk.NET
  `IMouse`/`IKeyboard` implementations backed by XInput2 device state.
- `src/XInput2Input/XEvent.cs`, `XGenericEventCookie.cs`,
  `XIDeviceEvent.cs`, `XIDeviceInfo.cs`, `XIEventMask.cs` — native
  interop struct definitions.
- `src/XInput2Input/XI.cs`, `XIEvent.cs`, `XIEventMaskHelpers.cs` —
  XInput2 constants and bitmask helpers.
- `src/Spectral/SpectralRange.cs`, `SpectralDistribution.cs` —
  wavelength-bin sampling grid and the N-sample spectral vector type.
- `src/Spectral/Radiance.cs`, `Irradiance.cs`, `RadiantFlux.cs` —
  physically-tagged unit wrapper types (no cross-unit arithmetic).
- `src/Spectral/CieObserver.cs`, `StandardIlluminants.cs`,
  `ColorMatchingFunctions.cs`, `CieXyz.cs` — CIE 1931 CMF/D65 tables
  and the sole radiance/irradiance → CIE XYZ integration path.
- `src/Spectral/ComplexIor.cs`, `Fresnel.cs` — spectral complex
  refractive index and dielectric/conductor Fresnel reflectance.
- `src/Spectral/Blackbody.cs` — Planck's law / Wien's law /
  Stefan-Boltzmann, from exact SI-2019 physical constants.
- `src/Assets/AssetManager.cs` — debounced watch → reload → notify
  core: path-keyed registry, per-path debounce window, and the
  reload loop that keeps last-good values on importer failure.
- `src/Assets/Handle.cs` — stable `Handle<T>` indirection consumers
  hold instead of a raw value, so a reload updates every holder.
- `src/Assets/IAssetImporter.cs` — the pluggable per-asset-kind import
  contract (`T Import(string absolutePath)`), reused unchanged for
  both cold load and hot reload.
- `src/Assets/DirectoryWatcher.cs` — real `FileSystemWatcher` wrapper;
  the only piece of the asset pipeline that touches the filesystem.
- `src/Assets/TextAssetImporter.cs` — trivial importer proving the
  watch → debounce → reload → notify pipeline end-to-end.
- `src/Rendering/RenderHost.cs` — owns `Window.Create`/`window.CreateOpenGL()`
  and drives `RenderPipeline.Execute` once per frame; exposes `Window`
  and `Gl` for other subsystems (e.g. `XInput2InputContext`) built on top.
- `src/Rendering/RenderPipeline.cs`, `IRenderPass.cs`, `RenderPassContext.cs`
  — ordered pass list, the per-pass contract, and the per-frame
  context (GL instance, framebuffer size, named output bag for
  inter-pass data handoff).
- `src/Rendering/ClearScreenPass.cs` — the sole pass in the default
  pipeline: clears color+depth to a fixed color, owns no GPU resources.
- `src/Rendering/GLBuffer.cs`, `GLTexture.cs`, `GLShaderProgram.cs` —
  RAII wrappers over GL buffer/texture/shader-program objects;
  deterministic `Dispose()` deletes the underlying GL name.
- `tests/Spectral.Tests/` — xUnit tests validating the above against
  known physical references (D65 white point, Brewster's angle, total
  internal reflection, Stefan-Boltzmann law, ...).
- `tests/Assets.Tests/` — xUnit tests for `src/Assets`: deterministic
  fake-clock/fake-importer tests for the debounce/reload logic, plus
  a real-`FileSystemWatcher`-on-a-real-temp-dir end-to-end test.
- `tests/Rendering.Tests/` — xUnit tests for `src/Rendering`'s GL-free
  logic: `RenderPipeline` execution/disposal order, `RenderPassContext`
  inter-pass output/input handoff.
- `src/App/App.csproj`, `src/XInput2Input/XInput2Input.csproj`,
  `src/Spectral/Spectral.csproj`, `src/Assets/Assets.csproj`,
  `src/Rendering/Rendering.csproj` — project configs (see below).
- `Chromancer.slnx` — solution file.

## Runtime/Tooling Preferences

- **.NET 10** (`<TargetFramework>net10.0</TargetFramework>`), single
  TFM, `OutputType=Exe`.
- **`dotnet` CLI** is the only build/run tooling — no
  Bun/Node/Make/shell scripts involved anywhere in this repo.
- Project settings in `src/App/App.csproj`: `Nullable=enable`,
  `ImplicitUsings=disable`, `AllowUnsafeBlocks=true`.
- **Linux/X11-only**: relies on `libX11`/`libXi` native libraries and
  the XInput2 X extension via P/Invoke — will not run on Windows/macOS as-is,
  and requires a live X11 display (not Wayland-native) to actually open a
  window and receive events.
- `App` depends on `Silk.NET.Input`, `Silk.NET.Input.Sdl`, `Silk.NET.SDL`,
  and `Silk.NET.Windowing` (for `WindowOptions`) — it no longer
  references `Silk.NET.OpenGL` or `Silk.NET.Windowing.Sdl` directly;
  those moved to `Rendering` along with window/GL-context ownership.
  `Rendering` depends on `Silk.NET.OpenGL`, `Silk.NET.Windowing`, and
  `Silk.NET.Windowing.Sdl`. All at 2.23.0, pulled via NuGet, no
  vendored native SDL binaries in-repo. `Spectral` and `Assets` have
  no external package dependencies beyond BCL (`System.Numerics` for
  complex Fresnel math; `System.IO.FileSystemWatcher` for asset
  hot-reload).

## Testing & QA

**xUnit**, via `tests/Spectral.Tests/`, `tests/Assets.Tests/`, and
`tests/Rendering.Tests/` (the only three test projects so far;
`src/App` and `src/XInput2Input` have no tests). Run the whole suite
with `dotnet test Chromancer.slnx`, or target a project directly, e.g.
`dotnet test tests/Spectral.Tests/Spectral.Tests.csproj`. There is no
`.github/workflows` or other CI config yet — tests run locally only.

`Spectral` tests validate against known physical references rather
than golden values: e.g. CIE D65 integrates to its published xy
chromaticity (0.3127, 0.3290), Fresnel reflectance matches closed-form
results at normal incidence/Brewster's angle/total internal
reflection, and Planck's law numerically integrates to the closed-form
Stefan-Boltzmann law. Follow this pattern — a physically-grounded
assertion, not just a recorded snapshot — for new `Spectral` tests.

`Assets` tests split by determinism: `AssetManagerTests` inject a fake
clock and fake `IAssetImporter<T>` so debounce-window/coalescing/
failure-handling behavior is asserted exactly with no real time or
disk I/O (fast, never flaky); `DirectoryWatcherEndToEndTests` uses a
real `FileSystemWatcher` on a real temp directory with a
bounded-timeout polling loop (never a fixed `Thread.Sleep` assertion)
to prove the actual OS-level watch path also works. Keep new
hot-reload tests on this same split — deterministic logic tests plus
one bounded real-filesystem smoke test — rather than asserting timing
precisely against a real watcher.

`Rendering` tests stay GL-free by construction: `RenderPipeline`/
`RenderPassContext` tests use a `RecordingPass` test double and never
construct a real `Silk.NET.OpenGL.GL` instance (a `RenderPassContext`
can legally hold `Gl = null!` as long as nothing in the test touches
it), so they run everywhere with no display or GPU required. Code that
*does* need a real GL context (`RenderHost`, `ClearScreenPass`, the
`GLBuffer`/`GLTexture`/`GLShaderProgram` wrappers) has no automated
test — `Silk.NET.OpenGL`'s `GL` is a concrete class wrapping native
function pointers, not mockable, and a real context needs a live X11
display. Verify that code by actually running the app
(`dotnet run --project src/App`) against a real `DISPLAY` and
inspecting the result (e.g. `import -window <id> shot.png` +
`convert shot.png -format "%[pixel:p{x,y}]" info:` to confirm a
specific pixel matches the configured clear color) rather than adding
it to the automated suite.

When adding a project's first test project, scaffold it with
`dotnet new xunit` and wire it up with `dotnet sln add`/
`dotnet add reference` per the Tool Selection & Strategy rules above,
not by hand-editing `.csproj`/`.slnx`.
</content>
