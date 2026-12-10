# Irregular Quad WFC Town Engine (Architecture, Snippets & Modding)

A technical reference and runnable C# reference implementation for an irregular-quad, dual-grid procedural town builder powered by two-pass Wave Function Collapse (WFC), 4-corner-frame bilinear mesh deformation, dynamic free-list GPU buffer batching, spatial prop placement, and runtime modding hooks.

---

## End-to-End Generation Pipeline

```mermaid
flowchart LR
    A["1. Hex-Patch Grid<br/>(Triangulate + Pair Merge + Subdivide)"] --> B["2. Ideal-Square Relaxation<br/>(255 iters, damping = 0.4)"]
    B --> C["3. Dual Graph<br/>(Corners, Squares, 4 Corner Frames m0..m3)"]
    C --> D["4. Dual Qubes (2x2x2)<br/>(Canonical ByteQube + Relation6)"]
    D --> E["5. Two-Pass WFC<br/>(Pass 1 Structural + Pass 2 Decor)"]
    E --> F["6. Bilinear Mesh Deformation<br/>(GetTs weights + m0..m3 lerp)"]
    F --> G["7. BigMeshMaster Batching<br/>(65k free-list GPU buffers)"]
    E --> H["8. PropPlacer & Wires<br/>(2m chunks, overlap hiding, catenary)"]
    I["9. ModEngine<br/>(JSON Manifests, Overrides, Hot-Reload)"] --> E
```

---

## Repository Map

| Path | Purpose |
| :--- | :--- |
| [config/defaults.json](config/defaults.json) | Machine-readable constants, world limits, 15+5 color palette hex codes, enums, library statistics, and prop/material catalogs |
| [docs/01-irregular-quad-grid.md](docs/01-irregular-quad-grid.md) | Hex-based streaming (`HexPatch` / `HexCluster` / `GridBit`), triangle-to-quad merging, subdivision, and exact ideal-square relaxation math |
| [docs/02-dual-graph-and-wfc.md](docs/02-dual-graph-and-wfc.md) | Dual-grid topology (`Corner`, `Square`, `Qube`, `Relation6`), canonical `ByteQube` normalization, handed `SideProfile` matching, and Two-Pass WFC |
| [docs/03-mesh-creation-and-batching.md](docs/03-mesh-creation-and-batching.md) | `Square.m0..m3` corner frames, bilinear `GetTs` mesh warping, winding flip, quantized storage, `BigMeshMaster` free-list batching, and AO/Shadow/Sandbank passes |
| [docs/04-rules-and-defaults.md](docs/04-rules-and-defaults.md) | Default constants, palettes, built-in library catalog, emergent architectural rules (seawalls, gardens, arches, stilts, propellers, wires), and `ProtoModule` authoring |
| [docs/05-modding-and-extensibility.md](docs/05-modding-and-extensibility.md) | Palette/material modding, runtime module/decor/prop injection, custom grid patches, Unity runtime hook lifecycle, and safe hot-reload workflow |
| [mods/example-mod.json](mods/example-mod.json) | Example JSON mod manifest overriding colors, module costs, custom Pass-2 roof decor, and roof props |
| [src/QuadWfcTown/MathTypes.cs](src/QuadWfcTown/MathTypes.cs) | Dependency-free vector/matrix math, `SbyteFloat3` / `ByteFloat2` quantization, and 2D 90° rotation helpers |
| [src/QuadWfcTown/01_IrregularQuadGrid.cs](src/QuadWfcTown/01_IrregularQuadGrid.cs) | `HexMath`, `HexPatchGenerator`, and 255-iteration `QuadRelaxer` |
| [src/QuadWfcTown/02_DualGraph.cs](src/QuadWfcTown/02_DualGraph.cs) | `VoxelType`, `ByteQube`, `DualCorner`, `DualSquare` (`m0..m3`), `DualQube` (`Relation6`), and `DualGraph` |
| [src/QuadWfcTown/03_WaveFunctionCollapse.cs](src/QuadWfcTown/03_WaveFunctionCollapse.cs) | `D4` `Orientation` math, handed `SideProfile`, `ModuleLibrary`, and `TwoPassWfcSolver` |
| [src/QuadWfcTown/04_MeshDeformerAndBatcher.cs](src/QuadWfcTown/04_MeshDeformerAndBatcher.cs) | `ModuleBuilder` bilinear mesh deformer, `BigMeshMaster` free-list batcher, and `ObjExporter` |
| [src/QuadWfcTown/05_PropPlacerAndRules.cs](src/QuadWfcTown/05_PropPlacerAndRules.cs) | Spatial `PropPlacer`, priority overlap hiding, `PropWire` catenary generator, and `StarterModuleSet` |
| [src/QuadWfcTown/06_ModdingHooks.cs](src/QuadWfcTown/06_ModdingHooks.cs) | `PaletteConfig`, JSON `ModManifest` loader, `ModEngine` runtime injection API, and `HotReloadTown` |
| [src/QuadWfcTown/Program.cs](src/QuadWfcTown/Program.cs) | End-to-end verification harness exercising all 6 stages (including modding & hot-reload) and exporting `.obj` meshes |

---

## Quick Start (.NET CLI)

Requires [.NET 8+ / 10 SDK](https://dotnet.microsoft.com/) (zero external NuGet packages):

```bash
dotnet build src/QuadWfcTown/QuadWfcTown.csproj -c Release
dotnet run --project src/QuadWfcTown/QuadWfcTown.csproj -c Release
```

Running `Program.cs`:
1. Generates and relaxes a hex-patch irregular quad grid (`255` iterations, ideal edge length `1.0`).
2. Builds a `DualGraph` with a seawall, an enclosed courtyard garden, a multi-color 2-story building, an overhanging bridge/arch, and a floating island block.
3. Compiles `StarterModuleSet` into `CornerDict` + `D4` orientations + handed `SideProfile` tables and runs the Two-Pass WFC solver.
4. Deforms canonical unit-cube meshes onto the irregular quads, batches them into `BigMeshMaster`, tests live remove/re-add slot reuse, and places props + catenary wires.
5. Loads `mods/example-mod.json` via `ModEngine`, injects custom decor/props/palette/cost overrides, hot-reloads the town cleanly, and exports `output/sample_town.obj` and `output/sample_town_modded.obj`.

---

## Porting Snippets to Unity

Each `01_*.cs` – `06_*.cs` file is self-contained and maps directly onto Unity types:
- Replace `Vec2`/`Vec3`/`Vec4`/`Mat4x4` in `MathTypes.cs` with `UnityEngine.Vector2`, `Vector3`, `Vector4`, `Matrix4x4` (or `Unity.Mathematics` `float2`/`float3`/`float4`).
- In `BigMeshMaster.FlushDirty()`, write directly into `UnityEngine.Mesh` (`SetVertices`, `SetNormals`, `SetTangents`, `SetUVs`, `SetTriangles`) with `IndexFormat.UInt16` (`maxVertsCount = 65535`).
- In your mod loader / `ProtoModule` compiler, load artist-authored unit-cube sub-meshes (`[-0.5, +0.5]` along X/Z, `[0, 1]` along Y) and assign `MappedMaterial` rules to auto-generate `CornerLookup` and `SideProfile` signatures at runtime or import time.
