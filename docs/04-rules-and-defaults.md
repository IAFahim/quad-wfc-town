# 04 — Default Rules, Constants, Palettes & How Architecture Emerges

The engine has **no explicit "build a spire" or "build an arch" button**. Every architectural feature emerges automatically from the **8-corner `ByteQube` states**, **cost weights**, **handed `SideProfile` constraints**, and **`PropNode` spatial overlap rules**.

---

## 1. Complete Default Constants & Limits

| Subsystem | Constant | Default Value |
| :--- | :--- | :--- |
| **Grid** | `hexScale` / `hexInvScale` | `12` / `0.0833333` (`1/12`) |
| **Grid** | `hexDistance` / `centroidScale` | `72` (`6 * 12`) / `32` |
| **Grid** | `planeToHex` / `hexToPlane` | `8.22` / `0.1216545` (`1/8.22`) |
| **Grid** | `bitRadius` / `bitExtent` / `bitMeshVertCount` | `10.5109` / `84` / `300` |
| **Grid** | `relaxIterations` / damping / `diagonal` | `255` / `0.4` / `sqrt(2)*0.5` (`0.70710678`) |
| **Graph** | `maxHeightMin` / `maxHeightMax` | `64` / `256` |
| **Graph** | `borderExtentMin` / `borderExtentMax` / `genExtent` | `256` / `512` / `96` |
| **Mesh** | `maxVertsCount` / `quadPerShadowMeshCount` | `65535` / `16383` |
| **Undo** | `Maker.maxActionCount` | `999` |
| **WFC** | `uniqueOrientationCount` / `uprightOrientationCount` | `48` ($O_h$) / `8` ($D_4$) |
| **WFC** | `voxelMaterialCount` | `15` |
| **WFC** | `arbitraryGroundOffset` / `arbitraryWaterOffset` | `0.2f` / `-0.1f` |
| **Props** | `byteToAngle` / `angleToByte` | `1.40625` (`360/256`) / `0.711111` (`256/360`) |
| **Props** | `chunkSize` / `chunkHalfSize` / `chunkInvSize` | `2.0f` / `1.0f` / `0.5f` |
| **Baking** | `AoBaker.texSize` / `texelSize` / `shadowMeshMaxVertCount` | `2048` / `0.00048828125` / `65532` |
| **Baking** | `ShadowBaker.windowSizeX` / `windowSizeY` | `32` / `32` |

---

## 2. Default Color Palettes

### 15 User Building Voxel Colors (`Palette`)

| Index | Enum | Hex | Index | Enum | Hex | Index | Enum | Hex |
| :---: | :--- | :--- | :---: | :--- | :--- | :---: | :--- | :--- |
| `0` | `Red` | `#EC4444` | `5` | `Color5` | `#84D662` | `10` | `Color10` | `#7279CF` |
| `1` | `Green` | `#F38D5B` | `6` | `Color6` | `#45CF70` | `11` | `Color11` | `#B95775` |
| `2` | `Blue` | `#F3D666` | `7` | `Color7` | `#49C8A5` | `12` | `Color12` | `#CFAA8C` |
| `3` | `Yellow` | `#D9E976` | `8` | `Color8` | `#49BACF` | `13` | `Color13` | `#B2A49D` |
| `4` | `Color4` | `#ACC37C` | `9` | `Color9` | `#539AFF` | `14` | `Color14` | `#DEDEDE` |

### 5 Environmental Colors (`MaterialMaster`)

| Property | Hex | Purpose |
| :--- | :--- | :--- |
| `backgroundColor` | `#659AA1` | Fog / ocean horizon sky color |
| `grassColor` | `#678070` | Enclosed courtyard lawn color |
| `roofColor` | `#DB8E60` | Terracotta roof tiles |
| `plateColor` | `#9E4E4A` | Metal/copper accents & plates |
| `stoneColor` | `#A6A6A6` | Cobblestones, seawalls, and stone trim |

---

## 3. Default Built-in Library Scale & Inventory

- **`CustomGridLibrary`**: `40` precomputed patches (`21` pure-quad at 0 subdivs, `15` at 1 subdiv, `3` at 2 subdivs, `1` 6-triangle at 3 subdivs), indexed across `70` weighted `genericPatches` + straight/centroid/curve variants.
- **`ModuleLibrary`** (~2.86 MB):
  - `2,094` structural `Module`s (`cost` `[-32768..60]`, `10,421` mesh refs, `229` prop refs, `25,861` decor refs)
  - `131` secondary `DecorModule`s (`cost` `[-160..6]`, `47` mesh refs, `186` prop refs)
  - `4,773` canonical `CornerLookup` entries (`59,345` total oriented candidates, `201` in the all-Empty Qube)
  - `14,679` unique `SideProfile`s, `904` unique `ModuleMesh`es, `2` `waterSides` profiles
- **28 Materials**: `House`, `HouseMirror`, `HouseOutline`, `Window`, `Door`, `Ground`, `Water`, `WaterShadow`, `Sandbank`, `Fence`, `Prop`, `Plants`, `Carnival`, `Hole0`, `Grid`, `Border`, `Voxel`, `HoverHighlight`, `Shade`, `Bird`, `Feathers`, `Debris`, `Dust`, `Splash`, `ColorPick`, `FlipVertically`, `NoAlphaBlit`, `VignetteOverlay`.
- **Prop Catalog by Role**:
  - **Doors (8)**: `Door_0..2`, `Door_Church`, `Door_Store`, `Door_Seaside`, `Door_Platform`, `Door_Awkward`
  - **Windows (8)**: `Window_1x1`, `Window_1x1_Diagonal`, `Window_2x1`, `Window_2x2`, `Window_2x2_Bottom`, `Window_2x2_Diagonal`, `Window_2x3`, `Window_Store`
  - **Rooftop & Spires (11)**: `Spire_0..3`, `Lighthouse`, `Clock`, `Hook`, `Hatch`, `ArchRoofLight`, `DoorWallLight`, `WallLanternLight`
  - **Courtyard & Garden (31)**: `Bench`, `Table`, `Chair`, `LawnFlowers_0..2`, `Plant_0..3`, `PlantGroup_0/2/3`, `Pot_0..2`, `GrowBox`, `GardenSculpture`, `Beehive`, `Birdhouse_0..2`, `Wellingtons`, `Spade`, `Rake`, `Mailbox`, `Manhole_4/5`, `Bin`, `ElectricBox`
  - **Seaside & Docks (8)**: `LifeRing`, `PlatformLadder`, `SeasideLadder`, `Binoculars`, `Railing`, `Step_0..1`, `FuelTank`
  - **Floating-Island Propellers (9)**: `Propeller_Left/Right`, `Propeller_Down_Left/Right`, `Propeller_Support_Left/Right`, `Propeller_SupportSide_Left/Right`, `PropellerWaterSplash`
  - **Wires (4)**: `ItalianWire`/`ItalianAnchor` (clotheslines), `CarnivalWire`/`CarnivalAnchor` (bunting flags)
  - **Ambient Life (6)**: `Bird`, `BirdLanding_*`, `Butterfly`, `ButterflyLanding`

---

## 4. How Every Architectural Rule Emerges

### A. Ground / Seawalls (`height == 0`)
- At `height == 0`, corners start as `Water (17)`. Clicking the water toggles a corner to `Ground (15)`, which builds stone seawalls, stepped docks, bollards, and seaside ladders wherever `Ground` borders `Water`, plus `Sandbanker` shoreline shading.
- The `arbitraryGroundOffset = 0.2f` shifts the ground plane relative to building floors so stone foundations sit naturally above water.

### B. Enclosed Grass Gardens vs. Cobblestone Plazas
- When a `Ground` courtyard is **open** to the sea or a street gap, WFC assigns stone/cobblestone paving modules (`SideProfile` open street boundary).
- When a ring of walls completely **encloses** an interior `Ground` area (`Wall` exterior profiles on all sides of the courtyard boundary, or `Ground` with enclosed-yard side profiles propagating inward), WFC cannot match an open-street boundary profile and instead propagates **grass/garden** side profiles across the enclosed interior—unlocking `LawnFlowers`, `PlantGroup`, `GardenSculpture`, `Bench`, and `Beehive` props.

### C. Multi-Color Walls & `cantTouchOtherColor`
- Because `ByteQube.GetIndexedMaterials` normalizes colors by order of appearance, a single `Module` can be tagged with `cantTouchOtherColor` or `reallyCantTouchOtherColor` on its `MappedMaterial` during `ModuleImporter` compilation.
- When two adjacent corners have **different** `VoxelType` colors, `ProtoModule` compiler enforces seam/partition wall profiles (like dividing party walls, corner quoins, or gable boundaries) instead of merging them into a single smooth facade.

### D. Roofs, Gables, Spires & Lighthouses
- Any Qube whose bottom corners are colored (`0..14`) and top corners are `Empty (18)` requires a **roof** profile on top (`v5`).
- Single isolated towers (1 corner solid surrounded by 3 empty corners, or small symmetric clusters) match steep conical or pointed roof modules (`Spire_0..3`), while larger rectangular footprints match pitched gables or flat terraces.
- Tall narrow vertical stacks trigger `Lighthouse` (with rotating beacon / lantern) or `Clock` tower decor on top faces.

### E. Arches & Covered Alleys
- When a solid block at `height >= 2` overhangs an empty space at `height - 1` (`Empty` below, `Color` above) with a solid pier nearby, the empty `Qube` underneath selects a low-cost **arch / vault / beam** module from the `201` empty-Qube candidates instead of leaving a sharp floating floor slab.

### F. Stilts vs. Floating-Island Trusses & Propellers
- An unsupported overhang above `Water (17)` at `height == 1` or `2` propagates a **stilt / scaffold column** downward into the water.
- If a cluster of blocks is completely disconnected from `Ground` high in the air (no path of vertical support profiles down to `height == 0`), support-seeking profiles cannot reach ground; the underside falls back to **iron truss / hull** modules carrying `Propeller_*` props!

### G. `PropPlacer` & `PropNode` Priority + `PropWire`
- Structural and decor modules emit `PropPlacement`s (`pos`, `scale`, `rotationByte`, `prop`, `corner`, `prioAdd`).
- `PropPlacer` hashes placed `PropNode`s into `2.0m` spatial chunks (`chunkSize = 2.0f`).
- Overlapping props within bounding radius register `overlap` edges; the higher-priority `PropNode` increments the lower-priority neighbor's `hideCount` (suppressing cluttered overlapping doors, windows, or benches without breaking WFC).
- Anchor props (`ItalianAnchor`, `CarnivalAnchor`) pair up with opposite anchors across streets/courtyards to span catenary `PropWire` clotheslines and festival bunting flags.

---

## 5. Authoring a Custom `ProtoModule` Pipeline

To build or mod a custom module library in Unity or any 3D engine:
1. Model modular pieces inside a `1 × 1 × 1` unit cube (`[-0.5, +0.5]` XZ, `[0, 1]` Y).
2. Tag each piece with its 8 corner `CornerState`s (`Unknown`, `Outside`, `Inside`) + color links + material flags (`cantTouchOtherColor`, `edgeProfile`, `attachment`, `blocker`).
3. At import time (`ModuleImporter` / `ProtoModuleCompiler`):
   - Generate all valid permutations for `CornerLookup` normalization.
   - Generate all `8` upright `D4` orientations (`Orientation`), deduplicating identical symmetric permutations.
   - Hash boundary edge geometry (`looseEdges` / vertex positions along each of the 6 unit-cube faces) into handed `SideProfile` IDs `(v0, v1)` + `v4/v5`.
   - Pack vertex attributes into quantized `SbyteFloat3` / `ByteFloat2` buffers for fast runtime `ModuleBuilder` deformation.

See [05_PropPlacerAndRules.cs](../src/QuadWfcTown/05_PropPlacerAndRules.cs) for the `PropPlacer`, `PropWire`, and `StarterModuleSet` reference implementation.
