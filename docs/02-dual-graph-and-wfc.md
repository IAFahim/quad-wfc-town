# 02 — Dual Graph & Two-Pass Wave Function Collapse

The engine does **not** place buildings inside the grid quads directly. Instead, users click on **dual corners** (`Corner`), and Wave Function Collapse (WFC) solves **dual cubes** (`Qube`), whose 8 corners straddle 4 neighboring voxel stacks at 2 adjacent heights.

---

## 1. Dual-Grid Topology (`Corner`, `Square`, `Qube`, `Relation6`)

```
Primal Quad (Grid)                 Dual Qube (WFC Cell)
v3 -------- v2                     Corner(x=0,z=1) -------- Corner(x=1,z=1)
|            |                          |                        |
|   Quad     |     ========>            |      Dual Square       |
|            |                          |    (shifted half-cell) |
v0 -------- v1                     Corner(x=0,z=0) -------- Corner(x=1,z=0)
```

- **Primal `Vert` -> Dual `Corner`**:
  - Each primal vertex becomes a vertical column (`Corner`) where the player adds, paints, or removes `Voxel`s at integer heights `0 .. maxHeight` (`maxHeightMin = 64`, `maxHeightMax = 256`).
  - Height `0` corresponds to sea/ground level; heights `>= 1` are building levels.
- **Primal `Quad` -> Dual `Square`**:
  - Each quad has 4 corners `(c0, c1, c2, c3)` and 4 horizontal neighbor links `Square.Relation(neighborSquare, indexInOther)`.
  - Crucially, because irregular quads from 3 stitched 120°-rotated patches do **not** have uniform global north/east/south/west axes, **every edge relation stores `indexInOther` (0..3)**: which side index `0..3` of `neighborSquare` faces back toward this `Square`!
- **Vertical Slice -> Dual `Qube` (2×2×2 corners)**:
  - Each `Qube` sits on a `Square` at integer floor `height`, sampling:
    - Bottom 4 corners `(0, 1, 2, 3)` = `Square.(c0, c1, c2, c3)` at `height`
    - Top 4 corners `(4, 5, 6, 7)` = `Square.(c0, c1, c2, c3)` at `height + 1`
  - Its 6 neighbors are stored in `Relation6`:
    - `0..3`: Horizontal neighbors from `Square.q0..q3` at the same `height`, preserving `indexInOther`.
    - `4`: Down neighbor (`height - 1`, `indexInOther = 5`).
    - `5`: Up neighbor (`height + 1`, `indexInOther = 4`).

---

## 2. Canonical `ByteQube` Normalization (`8` Corners → `4,773` Lookup Keys)

A `Qube` has 8 corners, each holding a `VoxelType` byte:

| Value | Enum Name | Role |
| :--- | :--- | :--- |
| `0..14` | `Red .. Color14` | 15 user-selectable paint colors (`voxelMaterialCount = 15`) |
| `15` | `Ground` | Solid sea-floor / ground pedestal at `height == 0` |
| `16` | `Any` | Wildcard (matches any solid/interior state) |
| `17` | `Water` | Water surface at `height == 0` |
| `18` | `Empty` | Empty air |

Directly storing modules for $19^8$ corner combinations would explode combinatorially. `ByteQube` reduces this space to **4,773 canonical `CornerLookup` entries** using a 3-stage normalization pipeline:

1. **Step A — `MarkHiddenCornersAmbiguous`**:
   - If corner $i$ is non-Empty and its **3 axial neighbors inside the 2×2×2 `ByteQube`** (flipping X, flipping Z, flipping Y) are also non-Empty, that corner is completely occluded inside solid masonry. Replace it with `Any (16)` so hidden interior corners never multiply module variants.
2. **Step B — `GetIndexedMaterials`**:
   - Scan corners `0..7` in order. Whenever a user paint color `< 15` is seen, remap it sequentially to local palette index `0, 1, 2, ...` in order of first appearance (preserving `Ground=15`, `Any=16`, `Water=17`, `Empty=18`).
   - Example: a red-and-blue wall `(Red=0, Blue=2)` and a yellow-and-pink wall `(Yellow=3, Color11=11)` both normalize to `(0, 1)`, sharing the exact same WFC module! The original corner colors are later read back during mesh UV assignment.
3. **Step C — `GetOptimalOrientation` (`D4` Upright Symmetry)**:
   - Even though `ByteQube` supports all `48` full octahedral ($O_h$) orientations (`uniqueOrientationCount = 48`), architectural modules preserve gravity ("up is up"), so runtime lookup tests the **`8` upright dihedral ($D_4$) orientations** (`uprightOrientationCount = 8`: 4 horizontal 90° rotations × 2 mirror flips).
   - It picks the orientation that produces the **lexicographically smallest** 8-byte `ByteQube` tuple and records `optimalOrientation`.

---

## 3. Handed `SideProfile` Matching

A module's local orientation `M_local` is composed with the Qube's canonical orientation `Q_opt`:

$$\text{combinedOrientation} = \text{MulOrientations}(Q_{\text{opt}}, M_{\text{local}})$$

Each module precomputes a `SideProfile` containing **10 `ushort` IDs**:
- Horizontal sides `0, 1, 2, 3`: **handed pairs** `(v0, v1)` (`v00/v01`, `v10/v11`, `v20/v21`, `v30/v31`), describing the cross-section profile viewed along the face from left-to-right.
- Vertical sides: `v4` (bottom) and `v5` (top).

### Why Horizontal Sides Need `(Get0, Get1)` Pairs
When Qube $A$ touches Qube $B$ across an arbitrary edge in an irregular quad grid:
- Side $s_A$ of $A$ runs in the **opposite direction** along the shared edge compared to side $s_B = \text{rel.indexInOther}$ of $B$.
- Additionally, if an orientation has `inverted == true` (mirrored), left and right swap.
- Therefore, horizontal connection compatibility checks:
  $$A.\text{Get0}(s_A) == B.\text{Get1}(s_B)$$
  whereas vertical faces match directly:
  $$A.\text{top}(v_5) == B_{\text{up}}.\text{bottom}(v_4)$$

By default, `ModuleLibrary` contains **14,679** unique `SideProfile` signatures and **2** `waterSides` profile IDs.

---

## 4. Two-Pass Wave Function Collapse

The solver splits WFC into **two sequential passes** per dirty `Qube`:

```mermaid
flowchart TD
    Q["Qube Updated<br/>(Corner voxels changed)"] --> N["Normalize ByteQube -> CornerLookup<br/>(59,345 total candidates across 4,773 keys)"]
    N --> P1["Pass 1: Structural WFC<br/>(2,094 Modules: walls, roofs, arches, stilts)"]
    P1 -->|"Arc-consistency via SideCounts<br/>& LastRemoved + lowest-cost collapse"| C1["Chosen Structural OrientedModule<br/>(stored on Qube)"]
    C1 --> P2["Pass 2: Decor WFC<br/>(131 DecorModules: chimneys, dormers, balconies, spires)"]
    P2 -->|"Filter by Module.decorModules<br/>& decorOverlaps exclusions"| C2["Chosen Decor OrientedModule"]
```

### Pass 1: Structural WFC (`Iterate0` / `Iterate1`)
1. **Populate (`FillQubePossibilities`)**: Look up the canonical `CornerLookup`, transform each candidate by `Q_opt`, and populate `qube.possibleModules`.
   - Note: Even the all-Empty `(18×8)` `Qube` has **201 candidate modules** in `ModuleLibrary`! Why? Because roofs, overhanging eaves, arches, stilts, trusses, balconies, and propellers protrude into neighboring empty Qubes and must match their supporting neighbor's `SideProfile` while costing more than the zero-cost pure-empty module when unsupported.
2. **Propagation (`SideCounts` + `LastRemoved`)**:
   - Instead of re-scanning all $M \times N$ pairs on every step, each Qube tracks `SideCounts` (how many remaining candidates support each `SideProfile` value on each of the 6 faces).
   - When removing a possibility drops a side profile's support count to `0`, `LastRemoved` pushes a propagation event to that face's neighbor in `Relation6`, removing all neighbor candidates that relied on the matching opposing profile.
3. **Collapse**: Pick the Qube with minimum remaining possibilities / lowest cost (`cost` ranges `[-32768..60]`, biased by deterministic spatial hash when tied so variety is reproducible across edits).

### Pass 2: Decor WFC (`IterateDecor`)
1. Once Pass 1 fixes a structural module on `Qube`, Pass 2 looks up that module's curated `decorModules` list (`131` secondary `DecorModule`s, cost `[-160..6]`).
2. Secondary decor candidates are propagated across neighbors and filtered using `ModuleLibrary.decorOverlaps` so adjacent rooftops/facades don't place colliding chimneys, dormers, or stairs into the same space.

See [02_DualGraph.cs](../src/QuadWfcTown/02_DualGraph.cs) and [03_WaveFunctionCollapse.cs](../src/QuadWfcTown/03_WaveFunctionCollapse.cs) for complete C# implementations.
