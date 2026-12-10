# 05 — Modding & Runtime Extensibility

Because the engine separates **grid topology**, **module rule tables**, **quantized geometry**, and **prop placement** into clean data registries (`Palette`, `MaterialMaster`, `CustomGridLibrary`, `ModuleLibrary`, `BigMeshMaster`, `PropPlacer`), almost every visual or architectural rule can be modded at runtime without rewriting the WFC solver or mesh deformer.

---

## 1. Palette & Material Modding

- **15 Building Colors (`Palette.voxelColors`)**:
  - Indexed `0..14` (`VoxelType.Red .. Color14`).
  - Overriding these hex/RGBA entries and calling `MaterialMaster.CreatePaletteTexture()` updates the 1D palette lookup texture read by the `House` material UV channel.
- **5 Environment Colors (`MaterialMaster`)**:
  - `backgroundColor`, `grassColor`, `roofColor`, `plateColor`, and `stoneColor` control global fog/horizon, courtyard lawns, terracotta roofs, metal plates, and stone trim.
- **Custom Materials (`BigMeshMaster`)**:
  - `BigMeshMaster` groups mesh buffers dynamically by `Material` (`BigMeshGroup`). Introducing a new `Material` on an injected `ModuleMesh` automatically creates a new `BigMeshGroup` buffer bucket (`maxVertsCount = 65535`).

---

## 2. Runtime Module & Rule Injection (`ModuleLibrary`)

Every structural and decor rule lives in `ModuleLibrary`:

```mermaid
flowchart LR
    M["Mod Manifest / Bundle"] --> P["PaletteConfig<br/>(15 + 5 Colors)"]
    M --> C["Cost Overrides<br/>(Shift WFC Preference)"]
    M --> D["Custom DecorModules<br/>(Pass-2 Mesh + OverlapTag)"]
    M --> PR["Custom PropPlacements<br/>(LocalPos01 + PriorityAdd)"]
    C --> ML["ModuleLibrary"]
    D --> ML
    PR --> ML
    ML --> HR["HotReloadTown()<br/>Deconstruct -> Solve -> Rebuild -> FlushDirty"]
```

### A. Overriding WFC Rule Preferences via `Cost`
- When multiple modules share the same `ByteQube` and compatible `SideProfile`s, Pass 1 WFC collapses to the **lowest `Cost`** candidate.
- Modding `WfcModule.Cost` (e.g., adjusting `costDelta`) shifts architectural probabilities cleanly—such as favoring grass courtyards, arches, or custom building variants—without deleting fallback rules or introducing solver contradictions.

### B. Registering Custom Structural Modules
1. Author a mesh inside the canonical unit cube (`[-0.5, +0.5]` XZ, `[0, 1]` Y), pack vertices/normals/tangents as `SbyteFloat3` and UVs as `ByteFloat2`.
2. Build its `SideProfile` (handed `(V0, V1)` horizontal edge IDs from `sideLookups` + vertical `V4` bottom / `V5` top).
3. Append the `WfcModule` to `ModuleLibrary.Modules` and register it into `CornerDict` for the target normalized `ByteQube` across its `8` upright $D_4$ orientations (`RegisterModuleForPattern`).

### C. Registering Pass-2 `DecorModule`s & `DecorOverlaps`
- To add rooftop spires, windmills, dormers, awnings, or wall details without touching structural `SideProfile` graphs:
  1. Append a `WfcDecorModule` with an `OverlapTag` (e.g., `"RoofFeature"` or `"WallFeature"`).
  2. Pair it into `ModuleLibrary.DecorOverlaps` against existing decors sharing that `OverlapTag` so Pass 2 never spawns colliding attachments on adjacent Qubes.
  3. Append `(decorIndex, localOrientation)` to the `DecorModules` list of target structural modules (e.g., exposed roof modules).

---

## 3. Custom Props, Overlap Rules & Wires (`PropPlacer`)

- **Injecting `PropPlacement`s**:
  - Attach `PropPlacement(propName, localPos01, scale, rotationByte, cornerIndex, priorityAdd, isWireAnchor)` to either structural or decor modules.
  - At placement time, `localPos01` is warped smoothly through the distorted `DualSquare` using `ModuleBuilder.GetTs` + `MultiplyPoint`.
- **Spatial Overlap Priority (`PropNode`)**:
  - `PropPlacer` hashes placed props into `2.0m` chunks (`chunkSize = 2.0f`, `chunkInvSize = 0.5f`).
  - Raising `PriorityAdd` ensures your custom mod prop wins overlap checks (`HideCount == 0`) and suppresses lower-priority default props within collision radius.
- **Custom Catenary Wires (`PropWire`)**:
  - Setting `IsWireAnchor = true` pairs nearby visible anchors across streets/courtyards to span custom hanging lines or banners.

---

## 4. Custom Grid Patches & Relaxation Presets

- **Grid Templates (`CustomGridLibrary`)**:
  - Custom `CustomGridPatch` assets store integer hex `verts`, a byte index list split at `quadTriCutoff` (triangles before, quads after), and `subdivisions` count (`0..3`).
- **Relaxation Tuning (`GridConstants`)**:
  - Adjusting `IdealQuadDiagonal` (`sqrt(2)/2` default), `RelaxDamping` (`0.4f`), and `RelaxIterations` (`255`) alters block scale and angular uniformity across the entire town grid.
- **World Limits (`Graph`)**:
  - Modding `maxHeightMax` (`256` default), `borderExtentMax` (`512`), or `genExtent` (`96`) expands buildable ceiling height and map radius.

---

## 5. Unity Runtime Hook Lifecycle & Safe Hot-Reload

When modding a compiled Unity build (via Harmony / BepInEx / MelonLoader on IL2CPP or Mono), these are the primary hook points:

| Lifecycle Hook Point | Purpose |
| :--- | :--- |
| `PaletteHolder.OnStart` / `MaterialMaster.CreatePaletteTexture` | Inject custom 15+5 color palettes and regenerate lookup textures |
| `GridGenerator.IteratePatch` | Swap or inject custom `CustomGridPatch` templates before relaxation |
| `ModuleLibrary.Setup` | Append custom `Module`, `DecorModule`, `ModuleMesh`, `CornerLookup`, and `DecorOverlaps` entries right after built-in tables load |
| `ModuleBuilder.ApplyModule` | Intercept deformed geometry or swap materials per Qube |
| `BigMeshMaster.GetBigMesh` | Register custom `Material` groups or override vertex capacity |
| `PropPlacer.PlacePropsInQube` | Spawn custom prefab props and register `PropNode` overlap priorities |

### Safe Hot-Reload Workflow (`ModEngine.HotReloadTown`)
Whenever a mod reloads rules or assets on an already-built town:
1. Call `ModuleBuilder.DeconstructQube` on every active Qube so `BigMeshMaster.ReturnMesh` returns vertex/triangle slots to the free-lists cleanly.
2. Apply mod manifest changes (`PaletteConfig`, cost overrides, custom decor/props).
3. Re-run `TwoPassWfcSolver.Solve` across active Qubes.
4. Rebuild deformed geometry (`ModuleBuilder.BuildQubeGeometry`) and spatial props (`PropPlacer.RebuildForQubes`).
5. Call `BigMeshMaster.FlushDirty()` to upload updated buffers in a single pass.

See [06_ModdingHooks.cs](../src/QuadWfcTown/06_ModdingHooks.cs) and [example-mod.json](../mods/example-mod.json) for a working implementation.
