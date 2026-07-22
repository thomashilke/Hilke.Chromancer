# Scene / View Refactor

## Problem

`src/App/Program.cs` (`OnLoad`, ~100 lines) currently does all of the
following inline, with no reusable abstraction:

- Builds the one hardcoded piece of scene content (a generated sphere mesh,
  a constant reflectance, a hardcoded light direction) and hands it straight
  into `SpectralShadingPass`'s constructor as five separate parameters.
- Constructs a `ThinLensCamera` (pure optics: focal length, f-number,
  dispersion, sensor sensitivity) but there is no camera *placement* —
  `SpectralShadingPass.Execute` hardcodes
  `Matrix4x4.CreateLookAt(new Vector3(0,0,3), Vector3.Zero, Vector3.UnitY)`
  and a fixed field of view, duplicated as
  `SpectralShadingPass.FieldOfViewYRadians` / consumed again in
  `SpectralResolvePass`'s `fieldOfViewYRadians` parameter — the projection
  used to rasterize the scene and the field angle used to compute vignetting
  have to be kept in sync by hand across two unrelated passes.
- Loads and wires the two shader `Handle<GLShaderProgram>`s, their
  `Reloaded` cleanup callbacks, and the `DirectoryWatcher`.
- Assembles `SpectralShadingPass` and `SpectralResolvePass` directly and
  pushes them onto `_renderHost.Pipeline`.

None of this is reusable: a second sphere, a second light, or a second
camera means editing pass constructors and `Program.cs` in lockstep. There
is also no notion of "render this scene from this camera into this
rectangle of the screen" — `SpectralResolvePass` always targets the full
default framebuffer at `(0, 0, FramebufferWidth, FramebufferHeight)`.

## Goal

Two new concepts, both in `src/Rendering` (see placement rationale below):

- **`Scene`** — the data the render result depends on: entities (mesh +
  transform + material) and lights. Pure data, no GL calls, no pass
  logic. `Program.cs` authors a `Scene` the way it currently authors loose
  locals.
- **`View`** — takes a `Scene`, a `Camera` (world placement + the existing
  `ThinLensCamera` optics), and a `Viewport` (a sub-rectangle of render
  target 0), and renders that scene through that camera into that
  rectangle. Internally it *is* the two-pass spectral pipeline
  (`SpectralShadingPass` → `SpectralResolvePass`) that today's `Program.cs`
  assembles by hand.

`Program.cs` should shrink to: build a `Scene`, build a `Camera`, build a
`View`, add the `View` to `RenderHost.Pipeline`, wire input. No pass
construction, no manual matrix math, no shader-handle plumbing.

## Design

### `Transform` (new, `src/Rendering/Transform.cs`)

Plain mutable data, matches the repo's "no DI, plain data + events"
convention (see `Assets.Handle<T>`, the planned UI parameter store):

```csharp
public sealed class Transform
{
    public Vector3 Position = Vector3.Zero;
    public Quaternion Rotation = Quaternion.Identity;
    public Vector3 Scale = Vector3.One;

    public Matrix4x4 LocalToWorld =>
        Matrix4x4.CreateScale(Scale)
        * Matrix4x4.CreateFromQuaternion(Rotation)
        * Matrix4x4.CreateTranslation(Position);
}
```

GL-free, unit-testable (matrix composition against known
position/rotation/scale cases) the same way `RenderPassContext`/
`RenderPipeline` are tested today.

### `Camera` (new, `src/Rendering/Camera.cs`)

Composes world placement with the *existing* `ThinLensCamera` (which stays
exactly as-is — it is optics/sensor only, on purpose, per its own doc
comment). `Camera` is the seam that was missing:

```csharp
public sealed class Camera
{
    public Transform Transform { get; } = new();
    public ThinLensCamera Lens { get; set; }
    public float FieldOfViewYRadians { get; set; } = MathF.PI / 4f;
    public float NearPlane { get; set; } = 0.1f;
    public float FarPlane { get; set; } = 100f;

    public Camera(ThinLensCamera lens) => Lens = lens;

    public Matrix4x4 ViewMatrix() =>
        Matrix4x4.CreateLookAt(
            Transform.Position,
            Transform.Position + Vector3.Transform(-Vector3.UnitZ, Transform.Rotation),
            Vector3.Transform(Vector3.UnitY, Transform.Rotation));

    public Matrix4x4 ProjectionMatrix(float aspect) =>
        CameraMath.CreatePerspectiveGL(FieldOfViewYRadians, aspect, NearPlane, FarPlane);
}
```

`CameraMath.CreatePerspectiveGL` is `SpectralShadingPass`'s existing
private `CreatePerspectiveGL` hoisted out verbatim — today it's private to
one pass; it needs to be shared once `SpectralResolvePass`'s vignetting
math and `SpectralShadingPass`'s rasterization both read `Camera`. This
also deletes the duplicated `FieldOfViewYRadians` constant — both passes
read `camera.FieldOfViewYRadians` off the same object.

### `LambertianMaterial` (new, `src/Rendering/LambertianMaterial.cs`)

```csharp
public sealed class LambertianMaterial
{
    public SpectralDistribution Reflectance { get; set; }

    public LambertianMaterial(SpectralDistribution reflectance) { ... }
}
```

A material *family* pairs one uniform-parameter type with one dedicated
fragment shader implementing that family's light-interaction model —
`LambertianMaterial` (a single flat `SpectralDistribution` reflectance) is
the first family; the metallic/roughness workflow, Bragg diffraction
gratings, and thin-film layers are the planned next ones, each its own
type + its own shader, not branches inside one uber-shader (matching the
prototype's existing "fixed N, not general" style used for spectral
bands/lights). The family type is GL-free data only — it never touches GL
itself, the same as `Scene`/`SceneEntity`.

### `SceneEntity` / `DirectionalLight` / `Scene` (new, `src/Rendering/Scene.cs` or split per type)

```csharp
public sealed class SceneEntity
{
    public Transform Transform { get; } = new();
    public GLMesh Mesh { get; }
    public LambertianMaterial Material { get; set; }

    public SceneEntity(GLMesh mesh, LambertianMaterial material) { ... }
}

public sealed class DirectionalLight
{
    public Vector3 DirectionWorld { get; set; }
    public SpectralDistribution Illuminant { get; set; }
}

public sealed class Scene
{
    public SpectralRange Range { get; }
    public List<SceneEntity> Entities { get; } = new();
    public List<DirectionalLight> Lights { get; } = new();

    public Scene(SpectralRange range) { ... }
}
```

`SceneEntity.Mesh` stays a plain `GLMesh` for now, not `Handle<GLMesh>` —
today's `Program.cs` builds the sphere with `SphereMeshGenerator`, not
through `Assets.MeshAssetImporter`, so there is no hot-reload indirection
to preserve yet. When a scene entity is authored from a hot-reloadable
mesh file, the caller subscribes to `Handle<GLMesh>.Reloaded` and updates
`SceneEntity.Mesh` in place — same pattern `Program.cs` already uses for
the two shader handles today. No new indirection mechanism needed;
`SceneEntity.Mesh` is just a mutable property.

`Reflectance` moves off `SceneEntity` onto `LambertianMaterial` — a mesh
describes shape, a material describes how that shape scatters light, and
the two don't belong on the same object. `SceneEntity.Material` is typed
as the concrete `LambertianMaterial` for now, not a common
`Material`/`IMaterial` base — with only one family implemented, a shared
base would be speculative (the repo avoids this kind of premature
abstraction elsewhere, e.g. `IRenderPass` staying a flat list instead of
a DAG scheduler). Introducing that base — and, just as importantly, the
per-material shader dispatch it implies (today's plan gives
`SpectralShadingPass`/`View` a single global `Func<GLShaderProgram>`
shading-program provider, which assumes one shader for every entity; a
second family needs the shading step to pick the program matching each
entity's material before drawing it) — is a **follow-up**, not part of
this refactor, and should land together when the second material family
is actually implemented.

`Scene.Lights` is a list from day one (trivially cheap to model as a list
even though today only one directional light exists) so
`SpectralShadingPass` can sum contributions instead of hardcoding a
single `_lightDirectionWorld` field — see pass changes below.

`Scene` deliberately excludes `ColorMatchingFunctions` — the CIE
standard-observer curve describes how spectral radiance is *perceived*
(integrated into CIE XYZ for display), not what the scene *is*; the same
scene renders under any observer/sensor response. `Scene.Range` stays,
though, because it's a genuine scene-data invariant: every entity's
`LambertianMaterial.Reflectance` and light's `Illuminant` is already a
`SpectralDistribution` sampled against a specific `SpectralRange`, and
`SpectralShadingPass`
already rejects mismatched ranges — `Scene.Range` is the canonical grid
the scene's own content is authored against. `ColorMatchingFunctions`
belongs to `View` instead (see below), alongside the shading/resolve
programs it also owns.

### `Viewport` (new, `src/Rendering/Viewport.cs`)

```csharp
public readonly record struct Viewport(int X, int Y, int Width, int Height);
```

A pixel rectangle within render target 0 (the default framebuffer). Not
tied to the window size — this is what makes multiple `View`s (e.g. a
future split view or picture-in-picture) representable later without
redesigning `View`.

### `View` (new, `src/Rendering/View.cs`) — implements `IRenderPass`

```csharp
public sealed class View : IRenderPass
{
    public Scene Scene { get; set; }
    public Camera Camera { get; set; }
    public Viewport Viewport { get; set; }

    // owns: its own off-screen RenderTarget (spectral XYZ accumulation,
    // sized to Viewport), the `ColorMatchingFunctions` used to integrate
    // spectral radiance into that XYZ target (perception/rendering
    // concern, not scene content — see `Scene` above), and the
    // shading/resolve GLShaderProgram handles.

    public View(
        GL gl,
        Scene scene,
        Camera camera,
        Viewport viewport,
        ColorMatchingFunctions cmf,
        Func<GLShaderProgram> shadingProgramProvider,
        Func<GLShaderProgram> resolveProgramProvider,
        float exposure,
        ToneMapOperator toneMapper) { ... }

    public string Name => "View";

    public void Execute(in RenderPassContext context)
    {
        // 1. bind/clear the owned RenderTarget, run the shading step:
        //    for each entity in Scene.Entities, draw with
        //    entity.Transform.LocalToWorld and camera.ViewMatrix()/
        //    ProjectionMatrix(aspectOfViewport); accumulate Scene.Lights.
        // 2. gl.Viewport(Viewport.X, Viewport.Y, Viewport.Width, Viewport.Height)
        //    then run the resolve step, reading Camera.Lens, writing only
        //    that sub-rect of the real framebuffer context carries.
    }

    public void Dispose() { ... } // disposes owned RenderTarget + VAO
}
```

`View` does **not** introduce a nested `RenderPipeline` — with exactly two
fixed internal steps (shade, resolve), a `RenderPipeline` of one is
overengineering; `View.Execute` just calls the shading step then the
resolve step directly, in that order, matching the existing "flat list,
no scheduler" philosophy at one level down. If a third internal step is
ever needed, promoting to an inner `RenderPipeline` is a mechanical,
localized change.

`SceneEntity`-per-draw-call in the shading step and light summation in the
shader are the only behavior changes to `SpectralShadingPass`'s existing
per-pixel math; the N-band-loop/CIE-XYZ-accumulation logic itself is
untouched.

Resizing: `RenderTarget` has no `Resize` yet (documented as out of scope
in its own doc comment — "Fixed-size for now"), and `IRenderPass` has no
`Resize` hook yet either (the feature plan describes it as a future
architecture item, not yet implemented). `View` should therefore start
fixed-size, exactly matching today's behavior (the existing
`spectralTarget` is also never resized). Wiring `View` up to
`RenderHost.OnFramebufferResize` is real follow-up work, not blocking —
call it out as a TODO rather than scope-creeping this refactor.

### Where `Scene`/`View` live: `src/Rendering`, not a new project

Considered a new `src/Scene/` project (mirroring the "Materials" project
convention of "own project per concern"). Rejected for now:

- `View` must construct/drive `SpectralShadingPass`, `SpectralResolvePass`,
  `RenderTarget`, `GLShaderProgram` — all internal `Rendering` types. If
  `Scene`/`View` lived in a separate project depending on `Rendering`,
  fine; but `Rendering`'s own pass list (`RenderPipeline.AddPass`) needs to
  hold `View` instances too (`View : IRenderPass`), which would force
  `Rendering` to depend back on the new project — a cycle.
- The feature plan's project layout table already assigns `Rendering` =
  "GL resource wrappers, pass list, **camera/sensor model**, spectral
  resolve" — `Scene`/`Camera`/`View` are a direct, same-layer extension of
  that, not a new architectural layer.
- Repo convention leans against premature project splits (single `App`
  entry point, no DI container, `IRenderPass` kept a flat list instead of
  a scheduler). A `Scene` project is worth revisiting only when something
  outside `Rendering` needs to construct/consume `Scene` without pulling
  in GL — e.g. once `Materials` needs per-entity BRDF selection driven by
  the UI parameter store, at which point `IMaterial` should live wherever
  breaks that future cycle (likely: define the interface in `Rendering`,
  implement it in `Materials`, same seam `IRenderPass` already
  demonstrates).

## Migration steps

Each step keeps the app buildable and runnable; verify with
`dotnet build Chromancer.slnx` and `dotnet run --project src/App` (visual
smoke test: sphere still renders, spins, hot-reload still works) after
every step, not just at the end.

1. [x] **Add `Transform`.** New file, no callers yet. Unit test: known
   position/rotation/scale → expected `LocalToWorld` (compare against
   `Matrix4x4.CreateTranslation`/`CreateFromQuaternion`/`CreateScale`
   composed by hand in the test, same style as existing math
   validation tests).
2. [x] **Hoist `CreatePerspectiveGL` out of `SpectralShadingPass`** into a
   shared `internal static class CameraMath` in `Rendering`. No behavior
   change — `SpectralShadingPass` calls the moved method instead of its
   own private copy. Existing tests must still pass unmodified.
3. [x] **Add `Camera`**, wrapping `Transform` + `ThinLensCamera` +
   FOV/near/far, using `CameraMath.CreatePerspectiveGL`. Not wired to any
   pass yet.
4. [x] **Add `Viewport`.** Trivial value type, no callers yet.
5. [x] **Add `LambertianMaterial`, `SceneEntity`, `DirectionalLight`, `Scene`.**
   Pure data types, no GL, no callers yet. Unit tests: constructing a
   `LambertianMaterial`/`Scene`, adding entities/lights, asserting the
   read-back
   lists — GL-free per the existing `Rendering.Tests` convention
   (`RenderPipelineTests`, `RenderPassContextTests` use no real `GL`
   instance either).
6. [x] **Refactor `SpectralShadingPass`** to take `(GL gl, Func<GLShaderProgram>
   programProvider, RenderTarget target, Scene scene, Camera camera,
   ColorMatchingFunctions cmf)` instead of `(mesh, range, cmf, illuminant,
   reflectance, lightDirectionWorld)`. `Execute` loops `scene.Entities`,
   drawing each with its own `Transform.LocalToWorld` as `uModel`, and
   sums `scene.Lights` contributions (shader gains an outer loop over
   lights, mirroring its existing inner loop over spectral bands — same
   pattern, one level up). `scene.Range` replaces the standalone `range`
   constructor parameter; `cmf` stays a standalone parameter (`View`'s,
   not `Scene`'s — see the `Scene`/`View` design notes above) and is
   still validated against `scene.Range` like today. View/projection come
   from `camera.ViewMatrix()`/`camera.ProjectionMatrix(aspect)` instead of
   the hardcoded `CreateLookAt`. `FieldOfViewYRadians` const stays for now
   — `SpectralResolvePass`'s `fieldOfViewYRadians` parameter still
   defaults off it until step 7 refactors that pass to take a `Camera`
   directly; deleted then, not here. Update the shading GLSL if
   the light loop needs a max-light-count uniform array (bounded, e.g. 4
   lights, matching the prototype's "fixed N, not general" style used for
   spectral bands).
7. [x] **Refactor `SpectralResolvePass`** to take `Camera` instead of a bare
   `ThinLensCamera` (`camera.Lens`), and a `Viewport` instead of always
   assuming the full framebuffer — `gl.Viewport(viewport.X, viewport.Y,
   viewport.Width, viewport.Height)` replacing
   `gl.Viewport(0, 0, context.FramebufferWidth, context.FramebufferHeight)`;
   aspect ratio computed from `viewport.Width/Height`, not
   `context.FramebufferWidth/Height`. `fieldOfViewYRadians` parameter
   dropped — reads `camera.FieldOfViewYRadians`.
8. [x] **Add `View`.** Owns a `RenderTarget` sized to its `Viewport`, owns the
   two shader `Handle<GLShaderProgram>`s (constructed via an
   `AssetManager` + shader-directory path passed into its constructor,
   exactly the loading code currently inline in `Program.OnLoad`), and
   composes the refactored `SpectralShadingPass`/`SpectralResolvePass`
   internally. Implements `IRenderPass` so it drops straight into
   `RenderPipeline.AddPass`.
9. [x] **Rewrite `Program.cs`.** `OnLoad` becomes: build `Scene` (add the
   sphere entity + the one directional light, same values as today),
   build `Camera` (same `ThinLensCamera` construction as today, plus a
   `Transform` placed at `(0, 0, 3)` looking at the origin — replacing the
   `CreateLookAt` call that used to live in `SpectralShadingPass`), build
   `View` with a full-window `Viewport`, `_renderHost.Pipeline.AddPass(view)`.
   Delete the now-dead `_spectralShadingHandle`/`_spectralResolveHandle`
   fields from `Program` (ownership moved into `View`); `Program.Main`'s
   shutdown sequence drops the two `Handle<T>.Value.Dispose()` calls since
   `View.Dispose()` (called via `RenderPipeline.Dispose()`) now owns that.
   Auto-exposure calculation (`SpectralLambertianShading.Shade` reused for
   the max-radiance-to-luminance-1 mapping) stays in `Program.cs` — it's
   scene-authoring logic (depends on the specific light/reflectance
   chosen), not `View` machinery.
10. [x] **Update `Rendering.Tests`.** `RecordingPass`-style tests for `View`
    itself need a real `GL` context and are out of scope for automated
    tests per the existing convention (`RenderHost`/`ClearScreenPass`/GL
    wrappers have none either — "Verify that code by actually running the
    app"). Add unit tests only for the GL-free pieces: `Transform`,
    `Camera.ViewMatrix`/`ProjectionMatrix` (given a fixed position/
    rotation/FOV/aspect, assert against hand-computed matrices), `Scene`
    entity/light list management.
11. [x] **Final smoke test.** `dotnet run --project src/App`: sphere renders
    and spins identically to pre-refactor behavior; edit
    `assets/shaders/spectral_shading.glsl` on disk while running and
    confirm hot-reload still applies with no restart (proves `View`'s
    owned `Handle<GLShaderProgram>`/`DirectoryWatcher` wiring is
    equivalent to the code it replaced).
12. [x] **Cleanup.** Run `dotnet csharpier format` on every created/modified
    file (per `AGENTS.md`). Remove any now-unused `using` directives in
    `Program.cs` (`Silk.NET.OpenGL` most likely, since `GL` no longer
    needs to be threaded through `Program.cs` by hand once `View` owns
    it — confirm before deleting, `_renderHost.Gl` may still be read for
    other purposes). Update `docs/FEATURE_PLAN.md`'s architecture section
    if `Scene`/`View` should be reflected there (optional — this refactor
    is infrastructure for the existing plan, not a new checklist item;
    use judgment at that point based on how the plan documents other
    infrastructure).

## Non-goals (explicitly deferred)

- Per-entity pluggable materials (`IMaterial`/BRDF selection) — waits for
  the `Materials` checklist items to actually need it.
- `View`/`RenderTarget` resize support — waits for the general
  `IRenderPass.Resize` hook described (but not yet implemented) in the
  feature plan.
- Multiple simultaneous `View`s / split-screen — `Viewport` and `View`
  are designed so this falls out later without a redesign, but wiring two
  views into `Program.cs` today is out of scope; the goal is one `View`
  replacing today's two hand-assembled passes.
- Scene graph / hierarchical transforms (parent-child entities) — today's
  scene has one entity; flat `List<SceneEntity>` with independent world
  transforms is sufficient until a concrete need for hierarchy appears.
</content>
