# 01 — Irregular Quad Grid & Ideal-Square Relaxation

The engine's signature organic, hand-built look starts before a single house is placed: its ground plane is **not** a uniform square grid and **not** a Voronoi mesh. Instead, it is an **irregular, globally seamless quad-only mesh** built by subdividing randomly paired hex-grid triangles and relaxing every quad toward a unit square.

---

## 1. Hex Coordinate Math (`HexMath` & `GridConstants`)

At the coarsest level, space is tiled on a regular hexagonal lattice using integer cube/axial coordinates `(q, r, s)` where `q + r + s = 0` (`s = -q - r`).

Verified constants from `GridConstants` and `GridGenerator`:

| Constant | Value | Meaning |
| :--- | :--- | :--- |
| `hexScale` | `12` | Macro hex patch radius in fine hex units |
| `hexInvScale` | `1 / 12` (`0.0833333`) | Inverse of `hexScale` |
| `hexDistance` | `72` (`6 * 12`) | Distance step across macro clusters |
| `centroidScale` | `32` | Scale factor for centroid grid addressing |
| `planeToHex` | `8.22` | Plane-space to hex-space conversion multiplier |
| `hexToPlane` | `1 / 8.22` (`0.1216545`) | Hex-space to plane-space unit scale |
| `bitRadius` | `10.5109` | Spatial culling/streaming radius for `GridBit`s |
| `bitExtent` | `84` (`7 * 12`) | Extent of generated grid bits |
| `bitMeshVertCount` | `300` | Vertex budget per grid mesh chunk |
| `relaxIterations` | `255` | Maximum relaxation passes per `HexCluster` |
| `diagonal` | `sqrt(2) * 0.5` (`0.70710678`) | Half-diagonal of an ideal `1.0 × 1.0` square |
| Relaxation damping | `0.4` | Step multiplier applied to accumulated vertex deltas |

### Axial-to-Plane Conversion
Using pointy-top axial coordinates `(q, r)` with unit hex spacing:

```csharp
// Axial (q, r) -> 2D plane (x, z)
x = scale * (sqrt(3) * q + (sqrt(3) * 0.5) * r)
z = scale * (1.5 * r)

// Plane (x, z) -> fractional axial (q, r)
q = ((sqrt(3) / 3) * x - (1 / 3) * z) / scale
r = ((2 / 3) * z) / scale
```

Because `q + r + s = 0`, rotating any hex coordinate by 60° CW or CCW (`RotateCW` / `RotateCCW` / `RotateCW2` / `RotateCCW2`) is exact integer arithmetic:
- **RotateCW (60°)**: `(q, r, s) -> (-r, -s, -q)`
- **RotateCCW (60°)**: `(q, r, s) -> (-s, -q, -r)`
- **RotateCW2 (120°)**: `(q, r, s) -> (s, q, r)`

---

## 2. Three-Level Streaming Architecture (`HexPatch` → `HexCluster` → `GridBit`)

To support a large continuous grid without visible seams or frame hitches, grid generation is factored into three nested levels driven by `MotivationCounter` (a reference-counted demand tracker centered around the camera/world focus):

```mermaid
flowchart TD
    P["HexPatch<br/>(CustomGridPatch template:<br/>triangles + quads, subdivs 0..3)"] --> C["HexCluster<br/>(3 stitched HexPatches rotated 120 deg,<br/>255 ideal-square relaxation steps)"]
    C --> B["GridBit<br/>(Finalized seamless Vert + Quad chunks<br/>for Dual Graph & Grid rendering)"]
```

1. **`HexPatch`**:
   - Holds raw integer hex-space vertices (`verts`) and an index stream (`quads`) split at `quadTriCutoff`:
     - Indices `0 .. quadTriCutoff - 1` are **triangles** (3 indices each).
     - Indices `quadTriCutoff .. end` are **quads** (4 indices each).
   - `subdivisions` controls how many times the patch is subdivided before relaxation.
2. **`HexCluster`**:
   - Stitches **3 `HexPatch`es** rotated `0°`, `120°` (`RotateCW2`), and `240°` (`RotateCW2` twice) around their shared cluster meeting point.
   - Deduplicates shared seam vertices so relaxation pulls continuously across patch boundaries without cracks.
   - Runs up to `255` relaxation iterations incrementally (`IterateCluster`).
3. **`GridBit`**:
   - Receives relaxed vertices (`verts`), constructs final `Vert` (up to 6 incident `Quad`s: `q0..q5`) and `Quad` (`v0..v3`) topology, and passes quads to `Graph` (`DualGraph`) for building placement.

---

## 3. `CustomGridLibrary`: How a Hex Becomes All-Quads

By default, `CustomGridLibrary` ships with **40 precomputed hex patch templates** grouped into `genericPatches` (70 weighted slots), `straightPatches`, `centroidPatches`, and `centroidCurvePatches`:

- **21 templates** at `subdivisions = 0` (already pure-quad, ~164–192 quads each)
- **15 templates** at `subdivisions = 1` (mixed triangles and quads)
- **3 templates** at `subdivisions = 2`
- **1 template** at `subdivisions = 3` (the minimal 6-triangle hex fan)

### Procedural Equivalent (Triangulate → Merge Pairs → Subdivide)
If you do not ship pre-authored templates, you can reproduce the exact topological diversity from scratch in three steps:

1. **Hex Triangulation**: Fill a regular hexagon of radius `N` with equilateral triangles (`6 * N^2` triangles).
2. **Random Triangle-Pair Merging**: Repeatedly pick an interior edge shared by two unmerged triangles and merge them into a **quad** (avoiding creating valence-2 dead ends or non-convex bowties). Some unpaired triangles remain—that is intentional and desirable because it creates valence-3 and valence-5 irregular vertices!
3. **Catmull-Clark-Style Quad Subdivision**:
   - **Every remaining Triangle (3 corners)** splits into **3 Quads** by inserting 1 face centroid and 3 edge midpoints (`(c0, m01, center, m20)` etc.).
   - **Every existing Quad (4 corners)** splits into **4 Quads** by inserting 1 face centroid and 4 edge midpoints (`(c0, m01, center, m30)` etc.).

After a single subdivision pass, **100% of faces are quads**:
- Triangle centroids become **3-valence** vertices (3 quads meeting at 120°).
- Original hex vertices remain **5-valence** or **6-valence** vertices depending on how many adjacent triangles merged.
- Quad-edge midpoints become clean **4-valence** vertices.

---

## 4. Ideal-Square Quad Relaxation (Exact Formula)

Once all faces are quads, `HexCluster` iteratively shapes every quad as close as possible to an axis-free **unit square** (side length `1.0`, circumradius `diagonal = sqrt(2) * 0.5`).

For every quad `(p0, p1, p2, p3)` in counter-clockwise order in the XZ plane:

1. Compute the quad centroid:
   $$c = \frac{1}{4}(p_0 + p_1 + p_2 + p_3)$$
2. Rotate the 4 corner offsets back into alignment with corner 0 and sum them:
   $$d = (p_0 - c) + \text{Rot}_{270}(p_1 - c) + \text{Rot}_{180}(p_2 - c) + \text{Rot}_{90}(p_3 - c)$$
3. Normalize `d` and scale to the ideal square corner distance `diagonal = sqrt(2) * 0.5`:
   $$r_0 = \text{normalize}(d) \cdot \frac{\sqrt{2}}{2}$$
4. Generate the 4 corners of the nearest ideal unit square around `c`:
   $$t_0 = c + r_0, \quad t_1 = c + \text{Rot}_{90}(r_0), \quad t_2 = c + \text{Rot}_{180}(r_0), \quad t_3 = c + \text{Rot}_{270}(r_0)$$
5. Accumulate vertex correction forces:
   $$\Delta[v_i] \mathrel{+}= (t_i - p_i)$$

After sweeping all quads in the cluster, update every free vertex with damping `0.4f`:

$$p[v] \mathrel{+}= 0.4 \cdot \Delta[v], \qquad \Delta[v] = (0, 0)$$

> **Why this works so well**: Unlike naive Laplacian smoothing (which shrinks curved boundaries and collapses areas), ideal-square projection preserves local scale (`edge length ≈ 1.0`) and pushes every corner angle toward `90°`, turning irregular 3-, 4-, 5-, and 6-valence junctions into smooth, organic town blocks where square architectural modules look naturally curved rather than squashed.

See [01_IrregularQuadGrid.cs](../src/QuadWfcTown/01_IrregularQuadGrid.cs) for the complete runnable C# implementation.
