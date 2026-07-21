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
        Resolve["XYZ -> exposure ->\nlinear sRGB -> OETF"]
    end

    subgraph Materials["src/Materials"]
        Macro["Macroscopic:\nGGX/Beckmann microfacet"]
        Meso["Mesoscopic:\nLEAN/LEADR or SGGX\nfrom height/normal maps"]
        Micro["Microscopic:\nKirchhoff / wave-optics\ndiffraction BRDF"]
    end

    Loop --> IC
    Loop --> Mgr
    Watcher --> Mgr
    Importers --> Mgr
    Mgr --> GL
    Loop --> Passes
    Passes --> GL
    Spectral --> Materials
    Spectral --> Resolve
    Materials --> Passes
    Passes --> Resolve
    IC --> Loop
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
- **Resize.** `IRenderPass` gets a `Resize(int width, int height)` member
  (default no-op) that `RenderPipeline` forwards from
  `RenderHost.OnFramebufferResize`, so passes owning window-sized
  `RenderTarget`s can reallocate at the new size; screen-only passes (like
  `ClearScreenPass`) ignore it.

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

### Project layout

Following the existing convention (`App` = orchestration only, everything
else isolated into its own referenced library project under `/src/`):

```
src/
  App/            (existing) window/loop, input wiring, top-level orchestration
  XInput2Input/   (existing) X11/XInput2 input backend
  Spectral/       units, wavelength sampling, CIE CMFs, complex IOR, Fresnel
  Assets/         file watcher, AssetManager, Handle<T>, importers
  Rendering/      GL resource wrappers, pass list, spectral resolve
  Materials/      macro/meso/micro BRDF implementations (depends on Spectral + Rendering)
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
- [ ] **Macroscopic BRDF.** GGX/Beckmann microfacet model with per-band
      Fresnel from complex IOR; validate dielectric and conductor presets
      (e.g. gold, copper) against tabulated n/k data and expected Fresnel
      reflectance at normal incidence.
- [ ] **Mesoscopic roughness.** Height/normal-map-driven statistical model
      (LEAN/LEADR or SGGX) with mip-consistent filtering; verify specular
      highlight energy stays stable as the surface recedes and mip level
      changes (no over- or under-blurring vs. the macroscopic baseline).
- [ ] **Microscopic diffraction BRDF.** Kirchhoff/wave-optics scattering
      term as a pluggable `Materials` module; validate against an analytic
      case (e.g. diffraction-grating peak angles from the grating equation,
      or a known thin-film interference color) before trusting it visually.
- [ ] **Comparative experiment harness.** One scene, one surface, runtime
      toggle between macro/meso/micro layers (reusing the existing
      `XInput2Input` context for live parameter tweaking) — the actual
      deliverable this plan exists to reach.
