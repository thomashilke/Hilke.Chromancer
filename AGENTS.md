# Repository Guidelines

## Project Overview

TestSDL is a small C#/.NET 10 linux desktop application which purpose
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


## Architecture & Data Flow

```
Program.cs (Main)
  → registers SDL windowing + SDL input platforms (Silk.NET.Windowing.Sdl / Silk.NET.Input.Sdl)
  → creates an IWindow (800x600)
  → OnLoad: builds XInput2InputContext(window)
       → InitializeXInput2()        (XIQueryVersion — verify XInput2 extension present)
       → InitializeXInputExtension() (XQueryExtension "XInputExtension" — resolve opcode)
       → EnumerateDevices()          (XIQueryDevice → wraps each device in XInput2Mouse / XInput2Keyboard)
       → SelectEvents / SelectXIEvents (XISelectInput / XISelectEvents on the window's native X11 handle)
  → subscribes to _input.Mice[*].Scroll/MouseDown/MouseMove and _input.Keyboards[*].KeyDown
  → _window.Update += _input.PollEvents   (drains the X11 event queue every frame)
       → XPending/XNextEvent → filter XInput2 generic events (XGenericEventCookie)
       → XGetEventData → unsafe cast payload to XIDeviceEvent*
       → HandleMouseEvent / HandleKeyboardEvent → raise Silk.NET IMouse/IKeyboard events
       → handlers in Program.cs print to Console
```

Key point: `XInput2InputContext` implements Silk.NET's `IInputContext`
(`IMouse`/`IKeyboard`), so the app-facing API looks like a normal
Silk.NET input backend even though every event is pumped by hand from
raw Xlib/XInput2 calls, bypassing SDL's own input handling entirely
once initialized.

## Key Directories

- `src/App/` — the entire application; single project, flat file
  layout (no sub-namespacing by folder).
- `tests/` — present but **empty**; no test project exists yet.
- `TestSDL.slnx` (repo root) — modern XML solution file referencing
  `src/App/App.csproj` under a virtual `/src/` solution folder.

## Development Commands

Standard `dotnet` CLI only — no custom scripts exist anywhere in the
repo.

```bash
dotnet build TestSDL.slnx          # build the solution
dotnet run --project src/App       # run the app (opens an SDL window; requires an X11 display)
dotnet build src/App/App.csproj    # build just the App project directly
```

There is no lint/format command configured (no `.editorconfig`, no
analyzers/StyleCop referenced in `App.csproj`).

## Code Conventions & Common Patterns

- **Namespaces** — The entire project lives in the `Hilke` namespace.
- **PascalCase** for types/methods/public members; `_camelCase` for
  private fields (e.g. `_xiOpcode`, `_mouseById`), matching standard
  C# style.
- **P/Invoke boundary is centralized** in `src/App/Bindings.cs` — all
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

- `src/App/Program.cs` — entry point (`Main`), window/event wiring,
  all `Console.WriteLine` demo output.
- `src/App/XInput2InputContext.cs` — core input context: X11 display
  setup, device enumeration, event selection, and the per-frame event
  pump (`PollEvents`).
- `src/App/Bindings.cs` — all native `libX11`/`libXi` P/Invoke
  declarations.
- `src/App/XInput2Mouse.cs`, `XInput2Keyboard.cs` — Silk.NET `IMouse`/
  `IKeyboard` implementations backed by XInput2 device state.
- `src/App/XEvent.cs`, `XGenericEventCookie.cs`, `XIDeviceEvent.cs`,
  `XIDeviceInfo.cs`, `XIEventMask.cs` — native interop struct
  definitions.
- `src/App/XI.cs`, `XIEvent.cs`, `XIEventMaskHelpers.cs` — XInput2
  constants and bitmask helpers.
- `src/App/App.csproj` — project config (see below).
- `TestSDL.slnx` — solution file.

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
- Dependencies are all `Silk.NET.*` 2.23.0 packages (`Silk.NET.Input`,
  `Silk.NET.Input.Sdl`, `Silk.NET.OpenGL`, `Silk.NET.SDL`,
  `Silk.NET.Windowing`, `Silk.NET.Windowing.Sdl`) — pulled via NuGet, no
  vendored native SDL binaries in-repo.

## Testing & QA

**No automated tests or CI currently exist.** `tests/` is an empty
directory, no test project is referenced from `TestSDL.slnx`, and
`App.csproj` has zero test-framework package references (no xUnit/NUnit/
MSTest). There is no `.github/workflows` or other CI config anywhere in the
repo. Verification today is manual: build and run the app
(`dotnet run --project src/App`) and confirm the SDL window opens and
mouse/keyboard console output appears as devices are used. If adding real
tests, you'll need to scaffold a new test project (e.g. via
`dotnet new xunit`) and add it to `TestSDL.slnx` — there is no existing
convention to follow yet.
</content>
