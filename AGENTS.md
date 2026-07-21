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
- Upon finishing an implementation task, format the code with `dotnet csharpier format` on created and modified files.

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

- `src/App/` — the executable entry point (`Program.cs`) and top-level
  orchestration only; the XInput2 input backend, spectral core, and
  asset system each live in their own referenced library project (see
  below).
- `src/XInput2Input/` — custom Linux/X11 XInput2 input backend
  (`IInputContext`/`IMouse`/`IKeyboard` over raw `libX11`/`libXi`
  P/Invoke).
- `src/Spectral/` — physically-based spectral rendering core: unit
  types (`Radiance`, `Irradiance`, `RadiantFlux`, `SpectralDistribution`),
  wavelength sampling (`SpectralRange`), CIE 1931 color-matching
  functions + XYZ integration, complex IOR, and Fresnel equations.
  Namespace `Spectral`.
- `src/Assets/` — hot-reload asset core: `AssetManager` (debounced
  watch → reload → notify pipeline), `Handle<T>` stable indirection,
  `IAssetImporter<T>`, a real `DirectoryWatcher` over
  `FileSystemWatcher`, and a trivial `TextAssetImporter` proving the
  pipeline end-to-end. Namespace `Assets`.
- `tests/Spectral.Tests/`, `tests/Assets.Tests/` — xUnit test
  projects, one per library, mirroring the `src/` project they cover.
- `TestSDL.slnx` (repo root) — modern XML solution file, `/src/` and
  `/tests/` solution folders.

## Development Commands

Standard `dotnet` CLI only — no custom scripts exist anywhere in the
repo.

```bash
dotnet build TestSDL.slnx          # build the solution
dotnet run --project src/App       # run the app (opens an SDL window; requires an X11 display)
dotnet build src/App/App.csproj    # build just the App project directly
dotnet test TestSDL.slnx           # run the test suite (Spectral.Tests, Assets.Tests)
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
- `tests/Spectral.Tests/` — xUnit tests validating the above against
  known physical references (D65 white point, Brewster's angle, total
  internal reflection, Stefan-Boltzmann law, ...).
- `tests/Assets.Tests/` — xUnit tests for `src/Assets`: deterministic
  fake-clock/fake-importer tests for the debounce/reload logic, plus
  a real-`FileSystemWatcher`-on-a-real-temp-dir end-to-end test.
- `src/App/App.csproj`, `src/XInput2Input/XInput2Input.csproj`,
  `src/Spectral/Spectral.csproj`, `src/Assets/Assets.csproj` —
  project configs (see below).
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
- App and XInput2Input depend on `Silk.NET.*` 2.23.0 packages
  (`Silk.NET.Input`, `Silk.NET.Input.Sdl`, `Silk.NET.OpenGL`,
  `Silk.NET.SDL`, `Silk.NET.Windowing`, `Silk.NET.Windowing.Sdl`) —
  pulled via NuGet, no vendored native SDL binaries in-repo. `Spectral`
  and `Assets` have no external package dependencies beyond BCL
  (`System.Numerics` for complex Fresnel math; `System.IO.FileSystemWatcher`
  for asset hot-reload).

## Testing & QA

**xUnit**, via `tests/Spectral.Tests/` and `tests/Assets.Tests/` (the
only two test projects so far; `src/App` and `src/XInput2Input` have
no tests). Run the whole suite with `dotnet test TestSDL.slnx`, or
target a project directly, e.g.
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

When adding a project's first test project, scaffold it with
`dotnet new xunit` and wire it up with `dotnet sln add`/
`dotnet add reference` per the Tool Selection & Strategy rules above,
not by hand-editing `.csproj`/`.slnx`.
</content>
