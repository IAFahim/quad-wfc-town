# 03 — Bilinear Mesh Deformation, Batching & Baking

Once WFC assigns an `OrientedModule` (and optional `DecorModule`) to a `Qube`, `ModuleBuilder` deforms canonical unit-cube sub-meshes onto the distorted irregular quad without per-vertex neighborhood queries, then packs them into `BigMeshMaster` free-list buffers.

---

## 1. Canonical Unit-Cube `ModuleMesh` Storage

Every structural and decor mesh in `ModuleLibrary` (904 canonical `ModuleMesh`es) is authored inside a standard `[-0.5, +0.5]` (or `[0, 1]`) unit cube:

| Field | Format | Meaning |
| :--- | :--- | :--- |
| `verts` | `SbyteFloat3` | 3 signed bytes (`-127..+127`) quantized to unit-cube local positions |
| `normals` | `SbyteFloat3` | 3 signed bytes quantized unit normals |
| `tangents` | `SbyteFloat3` | 3 signed bytes quantized tangent directions |
| `concavity` | `byte` | Per-vertex ambient occlusion / crease factor packed into `tangent.w` |
| `uvs` | `ByteFloat2` | 2 unsigned bytes `[0..255]` mapping `[0..1]` texture/palette coords |
| `outlineUvs` | `OutlineUv` (`byte`) | Packed edge-border info for `HouseOutline` ink lines |
| `tris` | `int[]` / `ushort[]` | Canonical triangle index buffer |
| `material` / `materialType` | `Material` / `byte` | Target batch material (`None=0, Ground=1, Dirt=2, Water=3`) |
| `corner` | `byte` | Which corner `0..3` provides the palette color (`Red..Color14`) for this sub-mesh |

---

## 2. Precomputed 4-Corner Frames (`Square.m0..m3`)

When a `Square` is integrated into `DualGraph`, it precomputes **4 `Matrix4x4` corner frames** (`m0, m1, m2, m3`), one for each corner `c0, c1, c2, c3` (`c0=(0,0), c1=(1,0), c2=(1,1), c3=(0,1)`):

For corner $k$ with plane position $p_k$:
- **Column 0 (Local X axis)**: edge vector along the local $+X$ edge leaving corner $k$
- **Column 1 (Local Y axis)**: `(0, 1, 0, 0)` (vertical world axis)
- **Column 2 (Local Z axis)**: edge vector along the local $+Z$ edge leaving corner $k$
- **Column 3 (Translation)**: `(p_k.x, 0, p_k.z, 1)`

Specifically:
- At `c0`: `X = p1 - p0`, `Z = p3 - p0`
- At `c1`: `X = p1 - p0`, `Z = p2 - p1`
- At `c2`: `X = p2 - p3`, `Z = p2 - p1`
- At `c3`: `X = p2 - p3`, `Z = p3 - p0`

> **Why 4 full 3D frames instead of plain bilinear corner lerp?**  
> Near non-orthogonal corners (e.g., 120° 3-valence junctions or 60° 6-valence junctions), pure corner-position interpolation shears surface normals inconsistently. Transforming a vertex by all 4 corner coordinate frames and blending those 4 transformed points preserves perpendicular wall corners, crisp window jambs, and smooth continuous curved facades across neighboring quads!

---

## 3. Bilinear Deformation Math (`ModuleBuilder`)

Let `v` be a vertex position after applying the combined `Orientation` matrix and offsetting from centered `[-0.5, +0.5]` into normalized `[0, 1]^3` cube coordinates (using `arbitraryGroundOffset = 0.2f` at `height == 0` ground/seawall transitions and `arbitraryWaterOffset = -0.1f` where water level applies).

1. **Compute bilinear corner weights `ts` (`GetTs(v)`)**:
   ```csharp
   float ix = 1f - v.x;
   float iz = 1f - v.z;
   Vector4 ts = new Vector4(
       ix * iz,   // weight for m0 (corner 0,0)
       v.x * iz,  // weight for m1 (corner 1,0)
       v.x * v.z, // weight for m2 (corner 1,1)
       ix * v.z   // weight for m3 (corner 0,1)
   );
   ```
   *(Notice `ts.x + ts.y + ts.z + ts.w == 1.0f` everywhere.)*

2. **Transform Position (`MultiplyPoint`)**:
   Each corner frame `m_k` transforms the vertical offset `(0, v.y, 0)` in its local frame, and the 4 results are blended by `ts`:
   ```csharp
   Vector3 heightOnly = new Vector3(0f, v.y, 0f);
   Vector3 pos =
       m0.MultiplyPoint(heightOnly) * ts.x +
       m1.MultiplyPoint(heightOnly) * ts.y +
       m2.MultiplyPoint(heightOnly) * ts.z +
       m3.MultiplyPoint(heightOnly) * ts.w +
       new Vector3(0f, floorHeight, 0f);
   ```
   Verify at the corners:
   - At `v = (0, y, 0)`: `ts = (1, 0, 0, 0)` $\Rightarrow$ `pos = p0 + (0, y + floorHeight, 0)`.
   - At `v = (1, y, 0)`: `ts = (0, 1, 0, 0)` $\Rightarrow$ `pos = p1 + (0, y + floorHeight, 0)`.
   - Inside `(0 < x, z < 1)`: smoothly interpolates both positions **and** corner tangents!

3. **Transform Normals & Tangents (`MultiplyVector`)**:
   ```csharp
   Vector3 worldNormal = Vector3.Normalize(
       m0.MultiplyVector(n) * ts.x +
       m1.MultiplyVector(n) * ts.y +
       m2.MultiplyVector(n) * ts.z +
       m3.MultiplyVector(n) * ts.w
   );
   Vector3 worldTangent = Vector3.Normalize(
       m0.MultiplyVector(t) * ts.x +
       m1.MultiplyVector(t) * ts.y +
       m2.MultiplyVector(t) * ts.z +
       m3.MultiplyVector(t) * ts.w
   );
   // Pack concavity into tangent.w for shader AO modulation
   Vector4 packedTangent = new Vector4(worldTangent.x, worldTangent.y, worldTangent.z, concavity01);
   ```

4. **Winding Flip on Mirrored Modules**:
   If `combinedOrientation.inverted == true` (odd reflection in $D_4$), reverse every triangle `(i0, i1, i2)` $\rightarrow$ `(i0, i2, i1)` so backface culling stays outward-facing.

5. **Color & Palette UVs**:
   Look up the `VoxelType` at `orientedCorner = combinedOrientation.cornerTransform[mesh.corner]`. For `VoxelType` `0..14`, map UV into the 15-color palette lookup texture (`MaterialMaster.materialTexture`).

---

## 4. Dynamic Free-List Mesh Batching (`BigMeshMaster`)

Building a separate `GameObject` + `Mesh` per module would generate tens of thousands of draw calls. Instead, `BigMeshMaster` groups geometry by `Material` (`BigMeshGroup`) into large dynamic `BigMesh` buffers (`maxVertsCount = 65535`, 16-bit index buffer):

```mermaid
flowchart LR
    MM["BigMeshMaster"] --> G1["BigMeshGroup (House)"]
    MM --> G2["BigMeshGroup (Window)"]
    MM --> G3["BigMeshGroup (Ground / Water)"]
    G1 --> BM1["BigMesh #0 (<= 65535 verts)<br/>Free-lists: availableIndexes, availableTris"]
    G1 --> BM2["BigMesh #1 (overflow)"]
```

- **Adding (`AddMesh`)**:
  - Pops free vertex slots from `availableIndexes` (or appends new vertices if the free-list is empty and capacity remains under `65535`).
  - Pops free triangle triplet slots from `availableTris` (or appends), remapping local triangle indices to the allocated vertex slots.
  - Records all allocated vertex/triangle slots inside the Qube's `ModuleContainer.bigMeshParts` (`BigMeshPart`) and sets `bigMesh.dirty = true`.
- **Removing (`ReturnMesh`)**:
  - Overwrites each returned triangle triplet in `tris` with `(0, 0, 0)` (degenerate zero-area triangles so the GPU instantly discards them without shifting any array indices).
  - Pushes vertex slots back to `availableIndexes` and triangle triplet offsets back to `availableTris`, setting `dirty = true`.
- **Flushing (`OnLateUpdate` -> `MaybeApply`)**:
  - Once per frame, only `BigMesh` buffers with `dirty == true` re-upload their vertex/index arrays to the GPU.
  - Editing a single voxel takes $O(\text{module verts})$ memory writes with **zero scene graph churn**.

---

## 5. Post-Mesh Shading Passes (`AoBaker`, `ShadowBaker`, `Sandbanker`)

1. **`AoBaker` (2048×2048 3D-Atlas Marching-Squares AO)**:
   - Maintains lightweight `ShadowMesh` proxies (`shadowMeshMaxVertCount = 65532`, `quadPerShadowMeshCount = 16383`) packed into a 2D-tiled 3D render texture atlas (`texSize = 2048`, `texelSize = 1/2048`).
   - Runs `spreaderShader` and `marchingSquaresShader` passes to diffuse soft multi-bounce ambient occlusion across adjacent modules and color bleed from painted walls onto neighboring plaster and cobbles.
2. **`ShadowBaker`**:
   - Orthographic directional shadow pass (`windowSizeX = 32`, `windowSizeY = 32` framing step) baking crisp sun shadows (`sunColor`, `shadowColor`, `bgColor`) and lamp-glow textures (`lampTex`) whenever town bounds or sun angle change.
3. **`Sandbanker`**:
   - Computes shoreline/water coverage around grounded `height == 0` corners to blend translucent coastal sandbanks into the ocean water mesh.

See [04_MeshDeformerAndBatcher.cs](../src/QuadWfcTown/04_MeshDeformerAndBatcher.cs) for the `ModuleBuilder`, `BigMeshMaster`, and `ObjExporter` implementation.
