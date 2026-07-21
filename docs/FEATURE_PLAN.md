# Spectral Renderer — Feature Plan

## Goal

Build a physically-based, spectrally-rendered surface-scattering testbed. Every
quantity that flows through the pipeline must carry a real physical unit and a
real physical magnitude — radiometric light transport in W·sr⁻¹·m⁻²·nm⁻¹, not
tristimulus RGB pretending to be physical. Color (sRGB) only exists at the very
last step, as a display transform of integrated CIE XYZ.

The renderer exists to **experiment**, specifically with surface roughness at
three different scales — macroscopic (statistical microfacet), mesoscopic
(resolved height/slope detail), microscopic (wave-optics diffraction) — and
how they interact with wavelength-dependent (complex) refractive index. Fast
iteration matters more than production robustness: shaders, textures, and
models must hot-reload from disk with no restart.

The camera/sensor is modeled by a thin lens with given focal length
and aperture. The scene is approximated to be at infinity and the
sensor located on the focal plane, so that all input rays are
perfectly focused on the sensor. However, the thin lens may still be
dispersive, an a sa result different wavelength comming from the same
scene location may be focused on different sensor's pixels. The idea
is to model color fringes and vignetting effect plausibly. The sensor
response is modeled by tone-mapper, for example ACES.

Non-goals for now: multi-platform input (X11/XInput2 only, per the existing
`XInput2Input` project), full scene authoring/editor UI, PBR asset pipelines
for arbitrary third-party content beyond loading normal maps and IBL assets.

## Architecture

```mermaid
flowchart TB
    subgraph App["src/App (entry point / orchestration)"]
        Loop["Window + frame loop\n(Silk.NET.Windowing)"]
    end

    subgraph Input["src/XInput2Input (existing)"]
        IC["IInputContext"]
    end

    subgraph Assets["src/Assets"]
        Watcher["FileSystemWatcher\n(debounced, per-root)"]
        Mgr["AssetManager /\nHandle<T> indirection"]
        Importers["IAssetImporter<T>\n(shader, texture, mesh)"]
    end

    subgraph Spectral["src/Spectral"]
        WL["Wavelength sampling\n(SpectralRange, N bins)"]
        CMF["CIE 1931 CMFs +\nXYZ integration"]
        Units["Unit types: Radiance,\nIrradiance, RadiantFlux,\nSpectralDistribution"]
        IOR["Complex IOR n(λ)+ik(λ)\n+ Fresnel (dielectric/conductor)"]
    end

    subgraph Rendering["src/Rendering"]
        GL["Silk.NET.OpenGL wrapper\n(buffers, textures, programs)"]
        Passes["Ordered pass list\n(explicit read/write resources)"]
        Camera["Thin-lens camera:\nfocal length, aperture,\nper-band dispersion"]
        Resolve["Camera (lens+sensor) ->\nexposure -> tone-map ->\nlinear sRGB -> OETF"]
    end

    subgraph Materials["src/Materials"]
        Macro["Macroscopic:\nGGX/Beckmann microfacet"]
        Meso["Mesoscopic:\nLEAN/LEADR or SGGX\nfrom height/normal maps"]
        Micro["Microscopic:\nKirchhoff / wave-optics\ndiffraction BRDF"]
    end

    subgraph UI["src/UI"]
        ImGuiOverlay["Silk.NET ImGui overlay"]
        Params["Live parameter store\n(camera + material knobs)"]
    end

    Loop --> IC
    Loop --> Mgr
    Watcher --> Mgr
    Importers --> Mgr
    Mgr --> GL
    Loop --> Passes
    Loop --> ImGuiOverlay
    Passes --> GL
    Spectral --> Materials
    Spectral --> Camera
    Camera --> Resolve
    Materials --> Passes
    Passes --> Resolve
    IC --> Loop
    ImGuiOverlay --> Params
    Params --> Camera
    Params --> Materials
```

### Spectral core (`src/Spectral`)

- **Wavelength sampling.** Fixed, configurable stratified bins across
  380–780 nm (default N≈32, ~12.5 nm spacing) rather than stochastic hero-
  wavelength sampling — this is a rasterizer, not a path tracer, and fixed
  bins let a single fragment-shader invocation loop over all bands and let
  diffraction's sharp per-wavelength peaks stay visible instead of being
  noise-averaged away. N is a build/runtime constant so it can be tuned
  against perf.
- **Units as types, not floats.** `Radiance`, `Irradiance`, `RadiantFlux`,
  `SpectralDistribution` (an N-sample vector tagged with the active
  `SpectralRange`) — arithmetic between incompatible units should not
  compile. BRDFs are unitless (sr⁻¹) and map irradiance → reflected
  radiance, matching standard radiometry.
- **CIE 1931 color-matching functions**, resampled onto the render's
  wavelength bins once at startup, used only at the final resolve step to
  integrate spectral radiance into CIE XYZ. RGB never appears before that
  point.
- **Complex IOR**, `n(λ) + i·k(λ)`, tabulated per-material (sourced from
  refractiveindex.info-style CSVs) and resampled onto the render's
  wavelength bins at import time. Drives Fresnel reflectance for both
  dielectrics and conductors — this is what makes gold look like gold
  instead of a yellow-tinted plastic.
- Reflectance textures authored in RGB (the common case) are spectrally
  *upsampled* to smooth reflectance curves at import time (Jakob–Hanika
  sigmoid-polynomial method) rather than naively broadcast per band — keeps
  energy conservation and avoids metamerism artifacts under non-D65
  illuminants.

### Asset hot-reload (`src/Assets`)

- `AssetManager` keyed by normalized absolute path; consumers hold a stable
  `Handle<T>` indirection so a hot-swapped GPU resource doesn't invalidate
  references held elsewhere.
- One `FileSystemWatcher` per watched root, recursive, with a debounce
  queue — editors/compilers commonly emit save-as-temp-then-rename bursts.
- Watcher callbacks run off the GL thread; they only enqueue change events.
  A single queue is drained once per frame on the render thread, since
  GL context calls are not thread-safe.
- `IAssetImporter<T>` per asset kind (GLSL shader, texture/image, mesh).
  Reload re-runs the *same* import path as first load. Shader reload keeps
  the last-good compiled program on failure and surfaces the compiler error
  (console + on-screen) instead of crashing or blanking the view.
- Shader `#include` dependencies are tracked so editing a shared header
  retriggers every dependent shader's reload, not just the touched file.

### Rendering (`src/Rendering`)

- Thin wrapper over `Silk.NET.OpenGL` for GPU resources (buffer, texture,
  shader program) with deterministic (RAII-style `IDisposable`) cleanup.
- No general-purpose render-graph scheduler — a single ordered list of
  passes with each pass declaring the resources it reads/writes. That's
  enough for an experimentation renderer and keeps pass ordering legible;
  revisit only if the pass count/dependency shape actually demands it.
- Spectral shading pass loops over the N wavelength bins in-shader and
  accumulates CIE XYZ per pixel (no per-band framebuffers/blending in the
  first cut). A resolve pass applies exposure, XYZ→linear-sRGB, and the
  display OETF — the only place values become "colors."
- **Render targets.** `GLFramebuffer` (RAII FBO wrapper, same style as the
  existing `GLBuffer`/`GLTexture`/`GLShaderProgram`) supports multiple color
  attachments per pass (MRT) via `AttachColor(index, texture)` +
  `glDrawBuffers`, plus an optional depth/stencil attachment; validates
  `glCheckFramebufferStatus` and throws on incomplete rather than silently
  producing a broken target. `RenderTarget` bundles a `GLFramebuffer` with the
  `GLTexture`s it owns — a pass that needs off-screen output constructs and
  disposes its own, per the existing "a pass owns its resources" rule.
  Scene-referred float data (accumulated CIE XYZ) lives in float targets
  (`Rgba16f`/`Rgb32f`); only the terminal resolve pass touches the
  fixed-format default framebuffer.
- **Handing a pass's output to a later pass** reuses `RenderPassContext`'s
  existing `SetOutput<T>`/`GetInput<T>` bag — a pass publishes a `GLTexture`
  under a string key after rendering into its `RenderTarget`; a later pass in
  the same ordered list reads it, binds it to a texture unit, and samples it.
  Pipeline order *is* the dependency graph; `GetInput` throws naming the
  missing key if a pass runs before whatever publishes what it needs.
- **`Scene`/`Camera`/`View`.** `Scene` is pure data (entities: mesh +
  `Transform` + material; `DirectionalLight`s), sampled against one
  `SpectralRange` — no GL calls, no pass logic. `View : IRenderPass` owns a
  `Viewport`-sized `RenderTarget` and composes the shading/resolve passes
  internally, rendering one `Scene` through one `Camera` into one
  sub-rectangle of the default framebuffer — the seam multiple simultaneous
  views (split-screen, picture-in-picture) will hang off later without
  redesigning `View` itself. `Program.cs` shrinks to authoring a `Scene`, a
  `Camera`, and a `View`, instead of assembling passes and shader handles by
  hand.
- **Resize.** `IRenderPass` gets a `Resize(int width, int height)` member
  (default no-op) that `RenderPipeline` forwards from
  `RenderHost.OnFramebufferResize`, so passes owning window-sized
  `RenderTarget`s can reallocate at the new size; screen-only passes (like
  `ClearScreenPass`) ignore it.

### Camera & sensor (`src/Rendering`)

- **Thin lens, scene at infinity.** Focal length `f` and aperture (f-number,
  `N = f / diameter`) define an idealized thin lens; the scene is approximated
  as infinitely far away so the sensor plane sits exactly at the lens's focal
  distance and every ray is nominally in perfect focus — no depth-of-field
  solve needed for out-of-focus scene content, only for the lens itself.
- **Per-band dispersion.** The lens's refractive index `n(λ)` is modeled with
  the Sellmeier equation (`n² - 1 = Σ Bᵢλ² / (λ² - Cᵢ)`, the standard
  optical-glass dispersion formula published coefficients are fit against —
  e.g. N-BK7, SF11) or, when only a lens's nd/Abbe-number spec is known, its
  simpler two-term Cauchy approximation (`n(λ) ≈ A + B/λ²`); either is
  resampled onto the render's wavelength bins the same way
  `Spectral.ComplexIor` already resamples imported n(λ)/k(λ) tables. That
  per-band `n(λ)` drives the lens's effective focal length per band (the
  thin-lens maker's equation), so the same scene point lands at a slightly
  different sensor pixel per wavelength. Accumulating the existing N-band
  loop through that *per-band* lens offset (rather than a single achromatic
  sample) is what produces plausible color fringing and radial vignetting
  without a real ray-traced lens simulation.
- **Sensor sensitivity.** A single scalar (or, later, a spectral responsivity
  curve) gain applied before the tone mapper — the sensor-side analogue of
  ISO — feeding the same `exposure` term the current resolve pass already
  has, not a separate code path.
- **Pluggable tone mapper.** The resolve pass's fixed sRGB-OETF-only step
  becomes `exposure -> tone-map operator -> linear sRGB -> OETF`; at least
  Reinhard and ACES (filmic) curves, selectable at runtime, validated against
  their published reference curves on a synthetic HDR test ramp — the same
  "validate against known references" discipline the rest of `Spectral` and
  `Rendering` already follow.
- **World placement.** `ThinLensCamera` (above) stays optics/sensor-only,
  matching its own single-responsibility doc comment; `Camera` composes it
  with a `Transform` (position/rotation) plus the field of view it derives
  from the lens and a free-standing far clip plane — the seam that turns
  pure optics into "where is this camera in the world, and what does it
  see."

### Geometry
Geometry meshes are typically indexed, and can have more or less any
vertex format, with at least space coordinates. Typical vertex
attributes includes:
- normal vector,
- uv coordinates,
- vertex albedo,
- tangent frame, either to define the local coordinate system for the
  normal vector, but also used to define the main direction of an
  anisotropic effect.
- any kind of (2D) tangent vector, typically defined in the local
  tangent frame.

Some of these attributes may also be specified by texture mapping, so
the most important aspect is the ability to have access to these
interpolated values in the fragment shader, either by interpolating
from vertex data, or evaluating texture maps.

### Materials (`src/Materials`)

Three pluggable BRDF layers, selectable per-surface at runtime so they can
be compared side by side on the same geometry:

- **Macroscopic** — standard statistical microfacet (GGX/Beckmann NDF +
  Smith shadow-masking), Fresnel term driven by the spectral complex IOR
  above. This is the baseline every other layer is compared against.
- **Mesoscopic** — roughness resolved *in* a height/normal map but still
  sub-pixel at render distance; needs texture filtering that stays
  energy-consistent across mip levels (LEAN/LEADR mapping or SGGX rather
  than naive normal-map mipmapping, which under-blurs specular highlights).
- **Microscopic** — wavelength-scale surface structure that produces actual
  diffraction (iridescence, grating-like color splitting) via a
  Kirchhoff/wave-optics BRDF term, evaluated per wavelength band using the
  same spectral core. This is the experimental payload the whole plan is
  in service of; expect it to be revised as models are tried.

### Parameter UI (`src/UI`)

- **Silk.NET ImGui overlay**, drawn as the last thing each frame (after the
  scene/resolve passes, before the buffer swap), sharing the render loop's
  existing GL context rather than opening a second one.
- **A live parameter store**, not per-widget global mutable state: a small
  plain-data type holding every experiment-facing knob (camera focal
  length/aperture/dispersion strength, sensor sensitivity, tone-mapper choice
  and its parameters, and — as later `Materials` steps land — per-layer
  roughness/IOR-preset selection). Shading/resolve passes read it once per
  frame the same way they already read a `Handle<T>` from `Assets` — no
  restart, no recompilation, matching the plan's hot-reload philosophy even
  though nothing here touches disk.
- **Input routing.** `XInput2Input` is a raw XInput2 backend that bypasses
  SDL's own input handling entirely (see the architecture diagram); ImGui's
  Silk.NET binding expects to own mouse/keyboard IO the normal way. The
  overlay needs an explicit priority rule — e.g. "if ImGui's IO says a widget
  is hovered/active this frame, XInput2-driven camera/scene navigation is
  suppressed for that frame" — instead of both consumers fighting over the
  same physical device events.

### Project layout

Following the existing convention (`App` = orchestration only, everything
else isolated into its own referenced library project under `/src/`):

```
src/
  App/            (existing) window/loop, input wiring, top-level orchestration
  XInput2Input/   (existing) X11/XInput2 input backend
  Spectral/       units, wavelength sampling, CIE CMFs, complex IOR, Fresnel
  Assets/         file watcher, AssetManager, Handle<T>, importers
  Rendering/      GL resource wrappers, pass list, camera/sensor model, spectral resolve
  Materials/      macro/meso/micro BRDF implementations (depends on Spectral + Rendering)
  UI/             Silk.NET ImGui overlay + live parameter store (depends on Rendering, Spectral, Materials)
```

## Implementation Checklist

- [x] **`Spectral` core.** `SpectralRange`/wavelength-bin sampling, unit
      types (`Radiance`, `Irradiance`, `RadiantFlux`, `SpectralDistribution`),
      CIE 1931 CMF tables resampled to the active bins + XYZ integration,
      complex IOR type with dielectric and conductor Fresnel equations.
      Validate against known references (D65 illuminant integrates to its
      published XYZ/xy chromaticity; a blackbody spot-check against Planck's
      law).
- [x] **`Assets` core, proven on a trivial asset type.** `AssetManager`,
      `Handle<T>`, debounced per-root `FileSystemWatcher`, `IAssetImporter<T>`
      interface. Wire up a throwaway text-file importer end-to-end first to
      prove the watch → debounce → reload → notify path works before any GPU
      resource is involved.
- [x] **`Rendering` bootstrap.** Move window/GL-context setup out of
      `Program.cs` into `Rendering`; GPU resource wrappers (buffer,
      texture, shader program) with deterministic disposal; empty
      ordered pass list that clears the screen. The renderer
      infrastructure should be architected as a list/DAG of passes, so
      that each pass handle its own resources and depends on data
      provided by previous passes.
- [x] **Shader hot-reload.** GLSL importer/compiler in `Assets`, wired
      through the watcher into `Rendering`; recompile-on-change with
      fallback-to-last-good-binary and visible compiler-error reporting.
      Verify by editing a shader on disk while the app runs and seeing the
      change apply with no restart.
- [x] **Texture + mesh hot-reload.** Image importer with RGB→spectral
      reflectance upsampling (Jakob–Hanika); mesh importer (pick one format,
      e.g. glTF) — both routed through the same watch/reload pipeline as
      shaders. Use Silk.NET.Assimp for importing meshes.
- [x] **Spectral shading pipeline skeleton.** Per-pixel N-band wavelength
      loop producing CIE XYZ; resolve pass (exposure → linear sRGB → OETF).
      Validate on a single Lambertian sphere under a known illuminant:
      output chromaticity should match the expected value analytically.
- [x] **Thin-lens camera & sensor model.** Extend the resolve pass with an
      idealized thin lens (focal length + aperture/f-number; scene at
      infinity so the sensor sits exactly at the focal plane) whose glass is
      modeled with the Sellmeier dispersion equation — falling back to its
      simpler Cauchy approximation when only nd/Abbe-number data is
      available — for `n(λ)`, reusing the same per-band resampling
      `Spectral.ComplexIor` already does for material IORs, so each spectral
      band focuses through a slightly different effective focal
      length/offset — producing plausible chromatic fringing and radial
      vignetting from the existing per-band loop rather than a single
      achromatic sample. Add sensor sensitivity (an ISO-like gain feeding
      `exposure`) and a pluggable tone-mapping operator (at least Reinhard
      and ACES) in place of the skeleton's direct OETF. Validate: Sellmeier
      coefficients for a known glass (e.g. N-BK7) reproduce its published
      nd/Abbe number; an on-axis point stays sharp and un-fringed at the
      lens's design wavelength and visibly disperses off-axis; each tone
      mapper reproduces its published reference curve on a synthetic HDR
      test ramp.
- [x] **Macroscopic BRDF.** GGX/Beckmann microfacet model with per-band
      Fresnel from complex IOR; validate dielectric and conductor presets
      (e.g. gold, copper) against tabulated n/k data and expected Fresnel
      reflectance at normal incidence.
- [ ] **Mesoscopic roughness.** Height/normal-map-driven statistical model
      (LEAN/LEADR or SGGX) with mip-consistent filtering; verify specular
      highlight energy stays stable as the surface recedes and mip level
      changes (no over- or under-blurring vs. the macroscopic baseline).
- [ ] **Microscopic diffraction BRDF.** Kirchhoff/wave-optics scattering
      term as a pluggable `Materials` module; validate against an analytic
      case (e.g. diffraction-grating peak angles from the grating equation
      or a known thin-film interference color) before trusting it visually.
- [ ] **Runtime parameter UI (Silk.NET ImGui).** Wire a Silk.NET ImGui
      overlay into the render loop as its own pass, backed by a live
      parameter store (camera focal length/aperture/dispersion, sensor
      sensitivity, tone-mapper choice/params today; material knobs as later
      `Materials` steps land) that shading/resolve passes read every frame —
      no restart, no recompile. Resolve the input-routing conflict between
      `XInput2Input`'s raw device events and ImGui's own IO capture (widget
      interaction must suppress camera/scene navigation that frame, not
      fight over the same events). Verify by dragging the aperture/focal-
      length/tone-mapper controls live and seeing the on-screen
      dispersion/vignetting/tone-mapping response change with no restart.
- [ ] **Comparative experiment harness.** One scene, one surface, runtime
      toggle between macro/meso/micro layers via the parameter UI (camera
      navigation stays on `XInput2Input`) — the actual deliverable this plan
      exists to reach.
