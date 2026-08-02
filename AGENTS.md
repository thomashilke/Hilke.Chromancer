# Repository Guidelines

## Project Overview

Chromancer is a C#/.NET 10 Linux desktop application experimenting with
physically-based **spectral** rendering and 3D scene navigation across
different input types. It opens a window (via
[Silk.NET](https://github.com/dotnet/Silk.NET)) and renders through a
hand-built OpenGL 4.6 pipeline that carries real per-wavelength
radiometry — not RGB — from light source through BRDF, thin-lens camera
optics, to sensor tone-mapping, while a **custom Linux XInput2 (X11)
input backend**, implemented from scratch via raw P/Invoke bindings to
`libX11`/`libXi`, supplies navigation input and exposes the physical
device that generated each event (something SDL's own input
abstraction doesn't expose directly). It is a prototype/research
codebase, not a shipped product, that has grown from a bare
input+window demo into an actual renderer: a Hillaire (EGSR 2020)
clear-sky atmosphere model, measured-IOR microfacet materials
validated against the MERL BRDF database, Jakob-Hanika RGB→spectrum
upsampling, image-based lighting, and a docfx documentation site with
an auto-generated BRDF-validation report.

## Tool Selection & Strategy
- NEVER manually rewrite or regenerate `.sln`, `.slnx`, or `.csproj` files to manage dependencies or projects.
- ALWAYS leverage native platform CLI tools via the bash environment tool when available.
- For C# / .NET project management, strictly use:
  * `dotnet new <template>` to initialize components.
  * `dotnet sln add <path>` to bind projects.
  * `dotnet add reference <path>` to chain internal dependencies.
- For moving and restructuring physical files, default to using standard system binaries like `mv`, `cp`, and `mkdir -p` instead of reading a file and printing it fresh into a new path.
- Upon finishing an implementation task, format the code with `dotnet csharpier format` on created and modified files.
- First-time repo setup: `dotnet tool restore` installs the pinned local
  tools in `dotnet-tools.json` (`husky` 0.9.1, `csharpier` 1.3.0, `docfx`
  2.78.5; `rollForward: false`). Git hooks are wired via
  `core.hooksPath=.husky`: the `pre-commit` hook runs `dotnet husky run`,
  which (per `.husky/task-runner.json`) runs `dotnet csharpier format` over
  every staged `*.cs` file automatically — the manual format step above is
  a safety net, not the only enforcement point.

## Architecture & Data Flow

Three independent windowed/CLI entry points share the same
`Rendering`/`Assets`/`Spectral`/`Materials` core; `src/App/Program.cs` is
the main one:

```
Program.cs (Main)
  → registers SDL input platform (Silk.NET.Input.Sdl)
  → builds RenderHost(options, RenderPipeline([ClearScreenPass]))
       → creates the IWindow, Window.Load creates the GL context → fires RenderHost.Loaded
  → RenderHost.Loaded: OnLoad wires the whole demo scene, in order:
       → AssetManager + ShaderService (hot-reload .glsl under assets/shaders/ via DirectoryWatcher)
       → Spectral.ClearSkyAtmosphere (CPU physical reference: DirectSunIrradiance for the sun's DirectionalLight.Illuminant)
       → Rendering.AtmosphereGpuBaker (GLSL-compute reimplementation of the same physics — real-time sky/IBL bakes)
       → ThinLensCamera (focal length/f-number/SellmeierGlass dispersion/DepthOfField/ToneMapOperator) wrapped by Camera+Transform
       → TurntableCameraController (mouse orbit/pan/zoom) and AutoExposure+PidController (continuous exposure metering)
       → Scene: SceneEntity graph (GLMesh + MaterialInstance<TParams> over LambertianMaterial/MetallicRoughnessMaterial families),
         mesh loaded via MeshAssetImporter → AssimpMeshSource (assets/meshes/tool.stl)
       → AtmosphereSkyTexture (baked sky dome, AtmosphereMaterial) + EnvironmentLight (ambient IBL,
         EnvironmentMapAssetImporter) + AtmosphereSunController (ties live sun direction to sky/direct-light/throttled-IBL rebakes)
       → View (an IRenderPass) added to the top-level RenderPipeline
       → the window's standard Silk.NET input context wired: mice → TurntableCameraController (gated by ImGui's `WantCaptureMouse`), keyboard arrows → live sun azimuth/elevation (gated by `WantCaptureKeyboard`) -- shared with the ImGui overlay controller
  → renderHost.Window.Update every frame: AssetManager.ProcessPendingReloads → input.PollEvents → sun controller Update
  → View.Execute each frame runs the inner spectral sub-pipeline via RenderPassContext's output/input bag:
       SpectralShadingPass ("SpectralXyz"/"SpectralDepth")
         → [AutoExposurePass, meters + updates Camera.Lens.Exposure]
         → CameraOpticsPass ("CameraOpticsRgb": dispersion + vignette + bokeh DoF)
         → SensorPass (exposure/shot-noise/tonemap/sRGB OETF/dither → the only pass writing the default framebuffer)
  → renderHost.Run() blocks until the window closes; RenderHost.Closing disposes GL-owned resources OnLoad created
    outside the pipeline (ShaderService, AtmosphereGpuBaker, EnvironmentLight, AtmosphereSkyTexture)
```

`src/FurnaceTest/Program.cs` follows the identical `RenderHost`/`OnLoad`/
`OnClosing` lifecycle but wires a different, purpose-built scene: a 10×11
material×roughness sphere grid (Filament-style "furnace test") lit by IBL
plus one flat punctual light, fixed exposure, no dispersion/noise, with
live toggles for environment source (`E`) and the `MultiScatterCompensation`
flag (`M`) — a visual energy-conservation check, not a general demo.
`src/BrdfBench/Program.cs` is a separate console `Exe` with no window/input
dependency at all: it validates `Materials`/`Rendering`'s BRDF math against
the MERL measured-BRDF database and is invoked by the docs build (see
*Docs & Asset Pipeline* below), not by a human running the app.

Key point: `XInput2InputContext` implements Silk.NET's `IInputContext`
(`IMouse`/`IKeyboard`), so the app-facing API looks like a normal
Silk.NET input backend even though every event is pumped by hand from
raw Xlib/XInput2 calls. `RenderHost` (in `Rendering`) is the only thing
that touches window creation/GL context creation across the whole repo.

## Solution Layout & Dependency Graph

`Chromancer.slnx` (modern XML solution file) has `/src/` (8 projects) and
`/tests/` (5 xUnit projects) solution folders. All target `net10.0`,
`Nullable=enable`, `ImplicitUsings=disable`. Internal `ProjectReference`
graph (arrows = "depends on"):

```
Spectral        XInput2Input   (no internal deps — leaves)
  |  \
  |   Materials
  |  /   |
Assets   |
   \     |
    Rendering
   /   |    \
App  FurnaceTest  BrdfBench      (FurnaceTest also -> XInput2Input)
```

- `Spectral` — no internal deps; BCL only (plus `System.Numerics` for Fresnel).
- `Materials` — → `Spectral` only.
- `Assets` — → `Spectral`; external: `Silk.NET.Assimp`, `Silk.NET.OpenGL`, `StbImageSharp`.
- `Rendering` — → `Spectral`, `Assets`, `Materials`; external: `Silk.NET.Input`, `Silk.NET.OpenGL`, `Silk.NET.Windowing[.Sdl]`, `TinyEXR.NET`.
- `App` — → `Rendering`, `Assets` (windowed `Exe`, standard Silk.NET SDL input context shared with its ImGui overlay); external: `Silk.NET.Input[.Sdl]`, `Silk.NET.SDL`, `Silk.NET.Windowing`.
- `FurnaceTest` — → `XInput2Input`, `Rendering`, `Assets` (windowed `Exe`, same shape `App` used to have); external: `Silk.NET.Input[.Sdl]`, `Silk.NET.SDL`, `Silk.NET.Windowing`.
- `BrdfBench` — → `Spectral`, `Materials`, `Rendering` (console `Exe`, no windowing/input deps at all).
- `XInput2Input` — no internal deps; external: `Silk.NET.Input`, `Silk.NET.Windowing[.Sdl]`.

Test projects mirror one-to-one: `Spectral.Tests`, `Assets.Tests`,
`Materials.Tests`, `Rendering.Tests`, `BrdfBench.Tests`. `App`,
`FurnaceTest`, and `XInput2Input` have **no** test project (see *Testing
& QA*).

## Key Directories

- `src/App/` — main demo executable (`Program.cs`): atmosphere sky-dome
  background, sun arrow-key control, gold/lambertian showcase objects,
  continuous auto-exposure + dispersion + film-grain camera effects.
- `src/FurnaceTest/` — second windowed `Exe`: 10×11 material×roughness
  sphere grid, IBL energy-conservation visual test harness (toggle `E`
  environment, `M` multi-scatter compensation).
- `src/XInput2Input/` — custom Linux/X11 XInput2 input backend
  (`IInputContext`/`IMouse`/`IKeyboard` over raw `libX11`/`libXi`
  P/Invoke). Unchanged in scope since the project's early days.
- `src/Spectral/` — physically-based spectral core: unit types
  (`Radiance`, `Irradiance`, `RadiantFlux`, `SpectralDistribution`),
  `SpectralRange`, CIE 1931 color matching + XYZ integration,
  `ComplexIor`/`Fresnel`, `Blackbody`, **plus** a Hillaire EGSR2020
  clear-sky atmosphere ray-marcher (`ClearSkyAtmosphere` +
  `AtmosphereMedium`/`AtmosphereRayMarch`/`TransmittanceLut`/
  `MultipleScatteringLut`/`EarthAtmosphereSpectra`), Jakob-Hanika RGB→
  spectrum upsampling (`RgbSpectralUpsampling`/`SigmoidPolynomial`), a
  Bruggeman two-phase mixer (`EffectiveMedium`), and a measured-IOR
  library for real metals/alloys (`MeasuredIorPresets`). Namespace
  `Hilke.Chromancer.Spectral`.
- `src/Materials/` — standalone microfacet BRDF math
  (`MicrofacetDistribution` GGX/Beckmann D/G1/G + multi-scatter Ess/Eavg
  tables, `MicrofacetBrdf` Cook-Torrance+Fresnel+Kulla&Conty
  compensation), depends only on `Spectral`. Namespace
  `Hilke.Chromancer.Materials`.
- `src/Assets/` — hot-reload asset core (`AssetManager`, `Handle<T>`,
  `IAssetImporter<T>`, `DirectoryWatcher`, `TextAssetImporter`) **plus**
  GL-free CPU decode/compute sources for meshes (`AssimpMeshSource` →
  `MeshData`), images (`LdrImage` via StbImageSharp), material textures
  (`SpectralImageSource` → `SpectralTextureData`, Jakob-Hanika upsampled
  per texel), shaders (`GlslShaderSource`, `#pragma vertex`/`fragment`
  split), and equirectangular environment maps
  (`EquirectangularMapping`, `EnvironmentIrradianceMap`,
  `EnvironmentSpecularPrefilter` — GGX split-sum prefilter, Karis 2013).
  Namespace `Hilke.Chromancer.Assets`.
- `src/Rendering/` — the largest project (49 files): `RenderHost` +
  `RenderPipeline`/`IRenderPass`/`RenderPassContext`, the
  shading→optics→sensor spectral sub-pipeline, camera/lens/DoF/tone
  mapping/auto-exposure, the atmosphere GPU-compute bake stack, the
  material family/instance system, GL RAII wrappers, and asset
  importers. See *Subsystem Reference* below. Namespace
  `Hilke.Chromancer.Rendering`.
- `src/BrdfBench/` — console CLI validating `Materials`/`Rendering`'s
  BRDF math against the MERL measured-BRDF database; writes the JSON
  report the docs site's BRDF-bench article is generated from.
  Namespace `Hilke.Chromancer.BrdfBench`.
- `tests/Spectral.Tests/`, `tests/Assets.Tests/`, `tests/Materials.Tests/`,
  `tests/Rendering.Tests/`, `tests/BrdfBench.Tests/` — xUnit test
  projects, one per corresponding `src/` library.
- `docs/` — docfx documentation site (`docfx.json`, `Docs.proj`,
  `articles/`, `tools/generate_brdf_bench_plots.py`) plus two
  hand-written planning docs (`FEATURE_PLAN.md`, `SCENE_VIEW_REFACTOR.md`).
  See *Docs & Asset Pipeline*.
- `assets/` — runtime content: `shaders/` (10 tracked `.glsl` files),
  `meshes/` (`tool.stl`, 14MB, tracked), `environment/`
  (`pretoria_gardens_4k.exr`, 92MB, tracked), `datasets/` (MERL BRDF
  database, ~3.3GB, **gitignored** — download manually, see below).
- `Chromancer.slnx` (repo root) — solution file, `/src/` and `/tests/`
  solution folders.

## Development Commands

```bash
dotnet tool restore                    # first-time: installs husky/csharpier/docfx local tools
dotnet build Chromancer.slnx           # build the whole solution
dotnet test Chromancer.slnx            # run every test project (Spectral/Assets/Materials/Rendering/BrdfBench.Tests)
dotnet run --project src/App           # main demo app (opens an SDL window; requires an X11 display)
dotnet run --project src/FurnaceTest   # energy-conservation visual test app (same X11 requirement)
dotnet run --project src/BrdfBench -c Release -- <merlDatasetDir> [--json <path>]  # BRDF validation CLI, no window
dotnet msbuild docs/Docs.proj          # regenerate BRDF-bench plots + build the docfx site (see below)
```

There is no lint command configured beyond csharpier formatting (no
`.editorconfig`, no analyzers/StyleCop referenced in any `.csproj`).

## Code Conventions & Common Patterns

- **Namespaces** — the entire project lives under the `Hilke.Chromancer`
  root namespace, further namespaced by project name (e.g.
  `Hilke.Chromancer.Rendering`, `Hilke.Chromancer.BrdfBench`).
- **PascalCase** for types/methods/public members; `_camelCase` for
  private fields, matching standard C# style.
- **GL-free "reference twin" pattern** — nearly every algorithmic type
  in `Rendering` has a pure-C# counterpart mirrored by a GLSL shader:
  `SensorResolve`↔`sensor_resolve.glsl`, `BokehDepthOfField`↔
  `bokeh_depth_of_field.glsl`, `ToneMapping`↔`luminance_log.glsl`,
  `SpectralLambertianShading`↔`lambertian.glsl`,
  `SpectralMetallicRoughnessShading`↔`metallic_roughness.glsl`,
  `CameraMath`, `GlassDispersion`. There is no shared GLSL `#include`
  mechanism — shared math (e.g. `ggxD`) is duplicated by hand between
  the C# reference and the shader; keep both in sync when changing one.
  This is what makes the physics unit-testable without a live GL context.
- **Material family/instance split** — `IMaterialFamily<TParameters>`
  (shared shader program + parameter-binding contract) paired with
  `MaterialInstance<TParameters>` (one entity's own parameter values),
  behind the non-generic `IMaterial` seam `SpectralShadingPass` draws
  through. Follow this shape (`LambertianMaterial`,
  `MetallicRoughnessMaterial`, `AtmosphereMaterial`) for new materials
  rather than ad hoc per-entity shader binding.
- **Cross-pass data handoff** — `RenderPassContext` is a per-frame
  struct with a string-keyed output/input bag (`SetOutput`/`GetInput`/
  `TryGetInput`); passes never reach into each other directly.
  `RenderPipeline` is a flat ordered `IRenderPass` list, deliberately
  **not** a render-graph scheduler — pass order in code IS the
  dependency graph.
- **P/Invoke boundary is centralized** in `src/XInput2Input/Bindings.cs`
  — all `[DllImport("libX11")]`/`[DllImport("libXi")]` externs live
  there only. `src/Assets/AssimpMeshSource.cs` similarly isolates the
  one native-library boundary for mesh import (`Silk.NET.Assimp`'s
  managed wrapper over `libassimp`, not hand-rolled P/Invoke).
- **Interop structs** (`XEvent`, `XGenericEventCookie`, `XIDeviceEvent`,
  `XIDeviceInfo`, `XIEventMask`) use `[StructLayout]` and mirror C
  struct layouts 1:1; constants live in dedicated int-constant classes
  (`XI.cs`, `XIEvent.cs`); bitmask helpers are isolated in
  `XIEventMaskHelpers.cs`.
- **`unsafe`/pointer code is expected** for XInput2 event payload casts
  and for `AssimpMeshSource`'s raw scene-pointer walk —
  `AllowUnsafeBlocks` is enabled project-wide in every project that
  needs it (`App`, `FurnaceTest`, `XInput2Input`, `Assets`, `Rendering`;
  **not** `Spectral`, `Materials`, `BrdfBench`).
- **Devices keyed by int ID**: `Dictionary<int, XInput2Mouse>`/
  `Dictionary<int, XInput2Keyboard>` map XInput2 device IDs to wrapper
  instances; `IReadOnlyList<IMouse>`/`IReadOnlyList<IKeyboard>` expose
  them publicly.
- **Event-driven, not DI** — no dependency-injection container anywhere
  in the repo; objects are constructed directly and wired via C#
  `event`/delegate subscriptions. Follow this pattern for new
  input/controller code (see `TurntableCameraController`,
  `AtmosphereSunController`).
- **Error handling is minimal/prototype-grade** in the app/input layers
  (some interface members intentionally `throw new
  NotImplementedException()`; native call results are largely
  unchecked); `Spectral`/`Materials`/`BrdfBench`'s numerical code is
  more careful (explicit domain clamps, `NaN`-safe accumulators) since
  it's directly validated by tests.
- **`ImplicitUsings` is disabled** — every file must have explicit
  `using` directives.
- **Testing philosophy is repo-wide, not just `Spectral`**: assert
  against closed-form physical/optical references, energy-conservation
  invariants, and independent quadrature cross-checks — never a
  recorded golden value. See *Testing & QA*.

## Subsystem Reference

### `src/Rendering/` (grouped; 49 files)
- **Pipeline core**: `RenderHost`, `RenderPipeline`, `RenderPassContext`,
  `IRenderPass`, `View` (composes `SpectralShadingPass` →
  `AutoExposurePass` → `CameraOpticsPass` → `SensorPass`),
  `ClearScreenPass`, `Viewport`.
- **Scene graph**: `Scene`, `SceneEntity`/`DirectionalLight`,
  `Transform`, `SphereMeshGenerator`.
- **Camera/optics**: `Camera`, `ThinLensCamera` (focal length, f-number,
  dispersion, sensor size/sensitivity/noise, `DepthOfField`),
  `CameraMath`, `GlassDispersion` (`SellmeierGlass`/`CauchyGlass`),
  `TurntableCameraController`, `CameraOpticsPass`,
  `BokehDepthOfField` (GL-free reference).
- **Sensor/tone-map**: `SensorPass`, `SensorResolve` (GL-free RGB
  twin), `SpectralResolve` (GL-free XYZ→sRGB reference used by offline
  bakes), `ToneMapping` (`Reinhard`/`Aces`), `AutoExposure`,
  `AutoExposurePass`, `PidController`.
- **Shading**: `SpectralShadingPass`, `SpectralLambertianShading`,
  `SpectralMetallicRoughnessShading`, `RenderTarget`.
- **Materials**: `IMaterial`, `IMaterialFamily`, `MaterialInstance`,
  `LambertianMaterial`, `MetallicRoughnessMaterial`, `AtmosphereMaterial`.
- **Atmosphere/sky**: `AtmosphereGpuBaker` (GLSL-compute reimplementation
  of `Spectral.ClearSkyAtmosphere`), `AtmosphereSkyTexture`,
  `AtmosphereEnvironmentImage`, `AtmosphereSunController`.
- **Environment/IBL**: `EnvironmentLight`, `EnvironmentMapAssetImporter`,
  `HdrEnvironmentImage` (TinyEXR.NET `.exr` loader).
- **GL RAII wrappers**: `GLBuffer`, `GLTexture`, `GLShaderProgram`,
  `GLFramebuffer`, `GLMesh`, `GLVertexArray` — deterministic
  `IDisposable` cleanup, sole low-level GL abstraction layer.
- **Shader/asset importers**: `ShaderService`/`IShaderService`,
  `ShaderAssetImporter`, `MeshAssetImporter`, `SpectralTextureAssetImporter`.

### `src/Spectral/` (beyond core CIE/Fresnel/units — already stable)
- **Atmosphere stack** (bottom-up): `AtmosphereMedium` (constants +
  phase functions) → `AtmosphereRayMarch` (internal ray-march engine) →
  `TransmittanceLut`/`MultipleScatteringLut` (precomputed grids) →
  `ClearSkyAtmosphere` (public facade: `Transmittance`,
  `DirectSunIrradiance`, `SkyRadiance`). `EarthAtmosphereSpectra` supplies
  tabulated solar-irradiance/ozone input spectra. `Vec3d` is a
  double-precision internal vector (float `Vector3` lacks precision at
  planet-radius scale).
- **Material/color stack**: `SigmoidPolynomial` + `RgbSpectralUpsampling`
  (Jakob-Hanika Gauss-Newton fit, run per-call not LUT-precomputed —
  callers with many pixels should cache by RGB value, see
  `Assets.SpectralImageSource`), `MeasuredIorPresets` (elemental n/k
  tables: Gold/Copper/Chromium/Nickel/Aluminium + alloys via
  `EffectiveMedium.Bruggeman` mixing).

### `src/Assets/` (beyond core AssetManager/Handle/DirectoryWatcher)
`MeshData`/`AssimpMeshSource`, `LdrImage` (StbImageSharp),
`SpectralImageSource`/`SpectralTextureData` (Jakob-Hanika texel
upsampling, cached by packed RGB key), `GlslShaderSource`,
`EquirectangularMapping`, `EnvironmentIrradianceMap` (cosine-weighted
convolution), `EnvironmentSpecularPrefilter` (GGX split-sum, Hammersley
sampling). GL-free by design; the matching `*AssetImporter` types that
do the GPU upload live in `Rendering`, not here.

### `src/BrdfBench/`
`Program.cs` (CLI: `<merlDatasetDir> [--json <path>]`) → `MerlBrdf`
(verbatim port of MERL's `BRDFRead.cpp`) → `BrdfSampleSet` (612 fixed
direction pairs) → `BrdfComparisonRow`/`RmseAccumulator` (5 RMSE-style
fidelity metrics per material/roughness) → `PrincipalPlaneComparison`
(fine-grained sweep, JSON-only) → `BrdfBenchReport`/
`BrdfBenchReportWriter` (JSON contract with
`docs/tools/generate_brdf_bench_plots.py`). `MaterialPreset`/
`MaterialPresets.All` catalogs 9 MERL metal samples (5 with real
measured IOR). `HemisphericalReflectance`/`ReflectanceRgb` bridge
spectral reflectance and RGB base color without illuminant contamination.

## Runtime/Tooling Preferences

- **.NET 10** (`<TargetFramework>net10.0</TargetFramework>`), single
  TFM throughout.
- **`dotnet` CLI** plus the local tools in `dotnet-tools.json` (husky,
  csharpier, docfx) are the only build/run/format/docs tooling — no
  Bun/Node/Make/shell scripts, except `docs/tools/generate_brdf_bench_plots.py`
  (Python 3, `matplotlib>=3.6` per `docs/tools/requirements.txt`), invoked
  only from `docs/Docs.proj`.
- **Linux/X11-only**: `FurnaceTest`/`XInput2Input` rely on `libX11`/
  `libXi` via P/Invoke and the XInput2 X extension — will not run on
  Windows/macOS, and require a live X11 display (not Wayland-native).
  `App` dropped this dependency (camera/sun navigation now runs off the
  window's standard Silk.NET SDL input context, see *Architecture &
  Data Flow*) and is Linux-only only insofar as the rest of the repo's
  toolchain is.
- **`Assets`/mesh import requires native `libassimp`** installed on the
  system (e.g. `libassimp5` on Debian/Ubuntu) — a system dependency, not
  a NuGet one, same pattern as `libX11`/`libXi`.
- Package deps by project (all Silk.NET packages at 2.23.0):
  `XInput2Input` — `Silk.NET.Input`, `Silk.NET.Windowing[.Sdl]`.
  `App`/`FurnaceTest` — `Silk.NET.Input[.Sdl]`, `Silk.NET.SDL`,
  `Silk.NET.Windowing`.
  `Rendering` — `Silk.NET.Input`, `Silk.NET.OpenGL`,
  `Silk.NET.Windowing[.Sdl]`, `TinyEXR.NET` (real `.exr` HDR loading).
  `Assets` — `Silk.NET.Assimp`, `Silk.NET.OpenGL`, `StbImageSharp`.
  `Spectral`/`Materials`/`BrdfBench` — no external package deps beyond
  BCL (`System.Numerics`, `System.Text.Json` for `BrdfBenchReport`).
- `Directory.Build.props` at the repo root is a genuinely empty stub
  (`<PropertyGroup/>`/`<ItemGroup/>`) — not currently wired to anything.

## Testing & QA

**xUnit**, via `tests/Spectral.Tests/`, `tests/Assets.Tests/`,
`tests/Materials.Tests/`, `tests/Rendering.Tests/`, and
`tests/BrdfBench.Tests/`. `src/App`, `src/FurnaceTest`, and
`src/XInput2Input` have no tests. Run the whole suite with
`dotnet test Chromancer.slnx`, or target a project directly, e.g.
`dotnet test tests/Rendering.Tests/Rendering.Tests.csproj`. No
`.github/workflows` or other CI config — tests run locally only.

**Repo-wide convention**: assert against closed-form physical/optical
references (Fresnel at Brewster's angle, CIE D65 chromaticity, Sellmeier
dispersion vs. datasheet Nd/Abbe numbers, GGX hemisphere-integrates-to-one,
Helmholtz reciprocity, energy-conservation invariants) or independent
numerical cross-checks (adaptive quadrature), never a recorded golden
value. Follow this pattern for any new test in any project.

- **`Rendering.Tests`** (24 files) stays strictly GL-free: no
  `Silk.NET.OpenGL.GL` instance is ever constructed. Camera/lens/DoF,
  sensor/tone-map, scene graph, atmosphere sky/sun math, and the
  turntable controller are tested as pure math or via minimal
  hand-written fakes (`FakeMouse` implementing `IMouse`, `FakeMaterial`
  implementing `IMaterial`, `RecordingPass` implementing `IRenderPass`)
  — no mocking framework anywhere in the repo. Code that *does* need a
  real GL context (`RenderHost`, GL passes, `GLxxx` wrappers, atmosphere
  bakers) has no automated test — verify it by running the app
  (`dotnet run --project src/App`) against a real `DISPLAY` and
  inspecting the result (e.g. `import -window <id> shot.png`).
- **`Assets.Tests`** (12 files) splits three ways: pure-math tests
  (`EquirectangularMappingTests`, `MeshDataTests`), fixture-driven image
  decode tests (`SpectralImageSourceTests`, 3 PNGs under `Fixtures/`),
  and genuine end-to-end tests with a real `FileSystemWatcher` + no
  fakes (`DirectoryWatcherEndToEndTests`,
  `SpectralTextureHotReloadEndToEndTests`) alongside a
  `FakeImporter<T>`+fake-clock `AssetManagerTests` suite for
  deterministic debounce-timing assertions. Keep new hot-reload tests on
  this same split.
- **`Materials.Tests`**/**`BrdfBench.Tests`** validate microfacet
  D/G1/Ess/Eavg and MERL-loader/RMSE/reciprocity logic against
  closed-form references and synthetic (uniform/index-valued) MERL
  fixtures written to temp files — never real MERL data (license-gated,
  not committed).
- **`Spectral.Tests`** unchanged in philosophy: known physical
  references (D65 xy chromaticity, Brewster's angle, total internal
  reflection, Planck/Stefan-Boltzmann), now extended to the atmosphere
  stack (transmittance/multi-scattering LUTs) and RGB-upsampling
  round-trips.

## Docs & Asset Pipeline

`docs/` is a [docfx](https://dotnet.github.io/docfx/) site
(`docs/docfx.json`, app name `SpectralRenderer`, `default`+`modern`
templates) with API reference auto-generated from `src/*/*.csproj`
metadata into `docs/api/`, plus hand-written articles
(`docs/articles/introduction.md`, `getting-started.md` — currently
stubs) and two large planning docs at the `docs/` root
(`FEATURE_PLAN.md`, `SCENE_VIEW_REFACTOR.md`).

`docs/Docs.proj` (MSBuild, default target `Docs`) orchestrates the full
build in three steps, run via `dotnet msbuild docs/Docs.proj`:
1. `GenerateBrdfBenchData` — runs `src/BrdfBench` against
   `assets/datasets/MERL-BRDF-Database/brdfs` (override with
   `-p:MerlDatasetDir=<path>`), writing `docs/data/brdf-bench/results.json`.
   Allowed to fail (`ContinueOnError=WarnAndContinue`) so docs still
   build off a previously generated JSON when the (gitignored,
   license-gated, ~3.3GB) MERL dataset isn't present locally — download
   it manually per <https://www.merl.com/brdf/> before running this step
   for the first time.
2. `GenerateBrdfBenchPlots` — runs
   `docs/tools/generate_brdf_bench_plots.py --data <json> --docs-dir docs/`
   (Python 3 + matplotlib), which **wipes and regenerates**
   `docs/articles/brdf-bench/*.md` + `toc.yml` and
   `docs/images/brdf-bench/*.svg` — one page per benchmarked material.
   Hard-fails only if no JSON exists at all.
3. `Docs` — runs `dotnet docfx docs/docfx.json`, producing the static
   site under `docs/_site/`.

`docs/.gitignore` excludes `_site/`, `api/`, and all BrdfBench-generated
content (`data/brdf-bench/`, `images/brdf-bench/`, `articles/brdf-bench/`)
since it's fully regenerated and/or license-gated — never hand-edit
those paths.

**Large binary assets**: `assets/shaders/*.glsl` (10 files) are small,
tracked, hand-authored GLSL. `assets/meshes/tool.stl` (14MB) and
`assets/environment/pretoria_gardens_4k.exr` (92MB) are large binaries
that **are** tracked in git despite their size (only
`/assets/datasets/` is gitignored) — be deliberate before adding more
large files under `assets/`; prefer the gitignore precedent
(`/assets/datasets/`) for anything dataset-scale or license-gated.
