using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace QuadWfcTown;

/// <summary>
/// Canonical unit-cube mesh part authored inside [-0.5, +0.5] XZ, [0, 1] Y.
/// Stores quantized SbyteFloat3 positions/normals/tangents, concavity, and ByteFloat2 UVs.
/// </summary>
public sealed class ModuleMesh
{
    public string MaterialName { get; }
    public MaterialType MaterialType { get; }
    public byte CornerIndex { get; } // 0..3: selects palette color from that Qube corner

    public List<SbyteFloat3> Verts { get; } = new();
    public List<SbyteFloat3> Normals { get; } = new();
    public List<SbyteFloat3> Tangents { get; } = new();
    public List<byte> Concavity { get; } = new();
    public List<ByteFloat2> Uvs { get; } = new();
    public List<int> Tris { get; } = new();

    public ModuleMesh(string materialName, MaterialType materialType = MaterialType.None, byte cornerIndex = 0)
    {
        MaterialName = materialName;
        MaterialType = materialType;
        CornerIndex = cornerIndex;
    }

    /// <summary>Adds a quad in unit-cube coordinates (p in [-0.5, +0.5] XZ, [0, 1] Y) with CCW right-handed winding.</summary>
    public void AddQuad(Vec3 a, Vec3 b, Vec3 c, Vec3 d, Vec3 normal, byte concavity = 255, Vec2? uv = null)
    {
        int baseIdx = Verts.Count;
        Vec3 n = normal.Normalized();
        Vec3 t = (b - a).Normalized();
        if (t.LengthSq < 1e-6f) t = new Vec3(1f, 0f, 0f);

        // Quantize positions with scale 60f so [-127, +127] covers [-2.11, +2.11] (spires, roofs, chimneys)
        SbyteFloat3 sn = SbyteFloat3.Pack(n, 127f);
        SbyteFloat3 st = SbyteFloat3.Pack(t, 127f);
        ByteFloat2 suv = ByteFloat2.Pack(uv ?? new Vec2(0.5f, 0.5f));

        foreach (Vec3 p in new[] { a, b, c, d })
        {
            Verts.Add(SbyteFloat3.Pack(p, 60f));
            Normals.Add(sn);
            Tangents.Add(st);
            Concavity.Add(concavity);
            Uvs.Add(suv);
        }

        Tris.Add(baseIdx + 0); Tris.Add(baseIdx + 1); Tris.Add(baseIdx + 2);
        Tris.Add(baseIdx + 0); Tris.Add(baseIdx + 2); Tris.Add(baseIdx + 3);
    }

    /// <summary>Emits 6 CCW right-handed faces of an axis-aligned box in unit-cube space.</summary>
    public void AddBox(
        float x0, float y0, float z0,
        float x1, float y1, float z1,
        byte concavity = 255)
    {
        AddQuad(new(x0, y1, z0), new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(0, 1, 0), concavity);
        AddQuad(new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1), new(0, -1, 0), concavity);
        AddQuad(new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0), new(x1, y0, z0), new(0, 0, -1), concavity);
        AddQuad(new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), new(x0, y0, z1), new(0, 0, 1), concavity);
        AddQuad(new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), new(x0, y0, z0), new(-1, 0, 0), concavity);
        AddQuad(new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), new(x1, y0, z1), new(1, 0, 0), concavity);
    }
}

/// <summary>
/// Tracks vertex and triangle slots owned by a single ModuleMesh inside a shared BigMesh buffer.
/// </summary>
public sealed class BigMeshPart
{
    public BigMesh? BigMesh { get; internal set; }
    public List<int> VertIndexes { get; } = new();
    public List<int> TriIndexes { get; } = new(); // Stores starting index (multiples of 3) in BigMesh.Tris
}

/// <summary>
/// Batched GPU mesh buffer per material (max 65,535 vertices for 16-bit index buffers)
/// with free-list slot recycling for zero-allocation live voxel edits.
/// </summary>
public sealed class BigMesh
{
    public const int MaxVertsCount = 65535;

    public string MaterialName { get; }
    public bool Dirty { get; internal set; }

    public List<Vec3> Verts { get; } = new();
    public List<Vec3> Normals { get; } = new();
    public List<Vec4> Tangents { get; } = new();
    public List<Vec2> Uvs { get; } = new();
    public List<int> Tris { get; } = new();

    public Stack<int> AvailableVertIndexes { get; } = new();
    public Stack<int> AvailableTriOffsets { get; } = new(); // Start offset of a 3-index triangle slot

    public int ActiveVertexCount => Verts.Count - AvailableVertIndexes.Count;
    public int ActiveTriangleCount => (Tris.Count / 3) - AvailableTriOffsets.Count;
    public int RemainingVertCapacity => MaxVertsCount - Verts.Count + AvailableVertIndexes.Count;

    public BigMesh(string materialName) => MaterialName = materialName;
}

/// <summary>
/// Manages BigMesh buffers grouped by material (BigMeshMaster).
/// </summary>
public sealed class BigMeshMaster
{
    public Dictionary<string, List<BigMesh>> Groups { get; } = new();
    public int FlushCount { get; private set; }

    private BigMesh GetOrCreateBigMesh(string materialName, int neededVerts)
    {
        if (!Groups.TryGetValue(materialName, out List<BigMesh>? list))
        {
            list = new List<BigMesh>();
            Groups[materialName] = list;
        }

        foreach (BigMesh bm in list)
        {
            if (bm.RemainingVertCapacity >= neededVerts)
                return bm;
        }

        var created = new BigMesh(materialName);
        list.Add(created);
        return created;
    }

    public BigMeshPart AddMesh(
        string materialName,
        IReadOnlyList<Vec3> verts,
        IReadOnlyList<Vec3> normals,
        IReadOnlyList<Vec4> tangents,
        IReadOnlyList<Vec2> uvs,
        IReadOnlyList<int> tris)
    {
        var part = new BigMeshPart();
        BigMesh bm = GetOrCreateBigMesh(materialName, verts.Count);
        part.BigMesh = bm;

        // 1. Allocate vertex slots (recycle free-list first, then append)
        for (int i = 0; i < verts.Count; i++)
        {
            int dstSlot;
            if (bm.AvailableVertIndexes.Count > 0)
            {
                dstSlot = bm.AvailableVertIndexes.Pop();
                bm.Verts[dstSlot] = verts[i];
                bm.Normals[dstSlot] = normals[i];
                bm.Tangents[dstSlot] = tangents[i];
                bm.Uvs[dstSlot] = uvs[i];
            }
            else
            {
                dstSlot = bm.Verts.Count;
                bm.Verts.Add(verts[i]);
                bm.Normals.Add(normals[i]);
                bm.Tangents.Add(tangents[i]);
                bm.Uvs.Add(uvs[i]);
            }
            part.VertIndexes.Add(dstSlot);
        }

        // 2. Allocate triangle triplet slots and remap local indices -> BigMesh vertex slots
        for (int i = 0; i < tris.Count; i += 3)
        {
            int i0 = part.VertIndexes[tris[i]];
            int i1 = part.VertIndexes[tris[i + 1]];
            int i2 = part.VertIndexes[tris[i + 2]];

            int triOffset;
            if (bm.AvailableTriOffsets.Count > 0)
            {
                triOffset = bm.AvailableTriOffsets.Pop();
                bm.Tris[triOffset] = i0;
                bm.Tris[triOffset + 1] = i1;
                bm.Tris[triOffset + 2] = i2;
            }
            else
            {
                triOffset = bm.Tris.Count;
                bm.Tris.Add(i0);
                bm.Tris.Add(i1);
                bm.Tris.Add(i2);
            }
            part.TriIndexes.Add(triOffset);
        }

        bm.Dirty = true;
        return part;
    }

    /// <summary>
    /// Collapses triangles to degenerate (0,0,0) and pushes vertex + triangle slots back to free-lists.
    /// </summary>
    public void ReturnMesh(BigMeshPart part)
    {
        if (part.BigMesh is not { } bm)
            return;

        foreach (int triOffset in part.TriIndexes)
        {
            bm.Tris[triOffset] = 0;
            bm.Tris[triOffset + 1] = 0;
            bm.Tris[triOffset + 2] = 0;
            bm.AvailableTriOffsets.Push(triOffset);
        }

        foreach (int vertSlot in part.VertIndexes)
            bm.AvailableVertIndexes.Push(vertSlot);

        part.TriIndexes.Clear();
        part.VertIndexes.Clear();
        part.BigMesh = null;
        bm.Dirty = true;
    }

    /// <summary>Simulates LateUpdate GPU mesh upload for all dirty BigMesh buffers.</summary>
    public int FlushDirty()
    {
        int flushed = 0;
        foreach (var list in Groups.Values)
        {
            foreach (BigMesh bm in list)
            {
                if (!bm.Dirty) continue;
                bm.Dirty = false;
                flushed++;
                FlushCount++;
            }
        }
        return flushed;
    }
}

/// <summary>
/// Implements the ModuleBuilder deformation math:
/// bilinear corner weights GetTs(v) + 4 corner frames m0..m3 + mirrored winding flip.
/// </summary>
public static class ModuleBuilder
{
    public const float FloorHeightScale = 1.0f;

    /// <summary>
    /// Exact bilinear weights ts = ((1-x)*(1-z), x*(1-z), x*z, (1-x)*z) for v in [0, 1]^3.
    /// </summary>
    public static Vec4 GetTs(Vec3 v01)
    {
        float ix = 1f - v01.X;
        float iz = 1f - v01.Z;
        return new Vec4(ix * iz, v01.X * iz, v01.X * v01.Z, ix * v01.Z);
    }

    /// <summary>
    /// Exact ModuleBuilder.MultiplyPoint: evaluates (0, v.y, 0) in all 4 corner frames
    /// and blends using bilinear weights ts.
    /// </summary>
    public static Vec3 MultiplyPoint(DualSquare sq, Vec4 ts, float localY, float floorBaseY)
    {
        Vec3 h = new(0f, localY, 0f);
        Vec3 p = sq.CornerFrames[0].MultiplyPoint(h) * ts.X
               + sq.CornerFrames[1].MultiplyPoint(h) * ts.Y
               + sq.CornerFrames[2].MultiplyPoint(h) * ts.Z
               + sq.CornerFrames[3].MultiplyPoint(h) * ts.W;
        return new Vec3(p.X, p.Y + floorBaseY, p.Z);
    }

    /// <summary>
    /// Exact ModuleBuilder.MultiplyVector: transforms direction vector by all 4 corner frames
    /// and blends using bilinear weights ts.
    /// </summary>
    public static Vec3 MultiplyVector(DualSquare sq, Vec4 ts, Vec3 dir) =>
        (sq.CornerFrames[0].MultiplyVector(dir) * ts.X
       + sq.CornerFrames[1].MultiplyVector(dir) * ts.Y
       + sq.CornerFrames[2].MultiplyVector(dir) * ts.Z
       + sq.CornerFrames[3].MultiplyVector(dir) * ts.W).Normalized();

    public static void DeconstructQube(DualQube qube, BigMeshMaster meshMaster)
    {
        foreach (BigMeshPart part in qube.MeshParts)
            meshMaster.ReturnMesh(part);
        qube.MeshParts.Clear();
    }

    public static void BuildQubeGeometry(DualQube qube, ModuleLibrary library, BigMeshMaster meshMaster)
    {
        DeconstructQube(qube, meshMaster);

        if (qube.CollapsedModule is { IsEmpty: false } structural)
        {
            WfcModule mod = library.Modules[structural.ModuleIndex];
            foreach (var (mesh, localOrient) in mod.Meshes)
            {
                int combined = Orientation.Multiply(structural.OrientationIndex, localOrient);
                AppendDeformedMesh(qube, mesh, Orientation.UprightOrientations[combined], meshMaster);
            }
        }

        if (qube.CollapsedDecor is { IsEmpty: false } decor)
        {
            WfcDecorModule dm = library.DecorModules[decor.ModuleIndex];
            foreach (var (mesh, localOrient) in dm.Meshes)
            {
                int combined = Orientation.Multiply(decor.OrientationIndex, localOrient);
                AppendDeformedMesh(qube, mesh, Orientation.UprightOrientations[combined], meshMaster);
            }
        }
    }

    private static void AppendDeformedMesh(
        DualQube qube,
        ModuleMesh mesh,
        Orientation orientation,
        BigMeshMaster meshMaster)
    {
        if (mesh.Verts.Count == 0 || mesh.Tris.Count == 0)
            return;

        // Height offset: shift height=0 ground/water slightly via ArbitraryGroundOffset / ArbitraryWaterOffset
        float floorBaseY = qube.Height * FloorHeightScale;

        // Read color UV coordinate from the oriented corner's VoxelType (0..14)
        int worldCorner = orientation.CornerForward[mesh.CornerIndex];
        byte voxelVal = qube.CornerValues[worldCorner];
        float paletteU = voxelVal < VoxelConstants.VoxelMaterialCount
            ? (voxelVal + 0.5f) / VoxelConstants.VoxelMaterialCount
            : 0.5f;

        var outVerts = new Vec3[mesh.Verts.Count];
        var outNormals = new Vec3[mesh.Verts.Count];
        var outTangents = new Vec4[mesh.Verts.Count];
        var outUvs = new Vec2[mesh.Verts.Count];

        for (int i = 0; i < mesh.Verts.Count; i++)
        {
            // Unpack from SbyteFloat3 (scale 60) and convert XZ from [-0.5, +0.5] to [0, 1]
            Vec3 rawPos = mesh.Verts[i].Unpack(1f / 60f);
            Vec3 posIn01 = new(rawPos.X + 0.5f, rawPos.Y, rawPos.Z + 0.5f);
            Vec3 oriented01 = orientation.ApplyPoint01(posIn01);

            Vec4 ts = GetTs(oriented01);

            // Apply arbitrary ground/water height offset when mesh represents ground/water transition at height=0
            float y = oriented01.Y;
            if (qube.Height == 0 && mesh.MaterialType == MaterialType.Ground)
                y = MathF.Max(0f, y + VoxelConstants.ArbitraryGroundOffset);
            else if (qube.Height == 0 && mesh.MaterialType == MaterialType.Water)
                y += VoxelConstants.ArbitraryWaterOffset;

            outVerts[i] = MultiplyPoint(qube.Square, ts, y, floorBaseY);

            Vec3 n = orientation.ApplyVector(mesh.Normals[i].Unpack());
            outNormals[i] = MultiplyVector(qube.Square, ts, n);

            Vec3 t = orientation.ApplyVector(mesh.Tangents[i].Unpack());
            Vec3 wt = MultiplyVector(qube.Square, ts, t);
            float concavity01 = mesh.Concavity[i] / 255f;
            outTangents[i] = new Vec4(wt.X, wt.Y, wt.Z, concavity01);

            Vec2 uv = mesh.Uvs[i].Unpack();
            outUvs[i] = mesh.MaterialName == "House" ? new Vec2(paletteU, uv.Y) : uv;
        }

        // Flip triangle winding whenever combined orientation has an odd mirror reflection!
        int[] outTris = new int[mesh.Tris.Count];
        if (orientation.Inverted)
        {
            for (int i = 0; i < mesh.Tris.Count; i += 3)
            {
                outTris[i] = mesh.Tris[i];
                outTris[i + 1] = mesh.Tris[i + 2];
                outTris[i + 2] = mesh.Tris[i + 1];
            }
        }
        else
        {
            mesh.Tris.CopyTo(outTris);
        }

        BigMeshPart part = meshMaster.AddMesh(mesh.MaterialName, outVerts, outNormals, outTangents, outUvs, outTris);
        qube.MeshParts.Add(part);
    }
}

/// <summary>
/// Exports active non-degenerate BigMesh geometry to Wavefront .obj for inspection in Blender or any 3D viewer.
/// </summary>
public static class ObjExporter
{
    public static void Export(BigMeshMaster meshMaster, string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var sb = new StringBuilder();
        sb.AppendLine("# QuadWfcTown Procedural Export");

        int vertexOffset = 1;
        foreach (var (matName, list) in meshMaster.Groups)
        {
            sb.AppendLine($"g {matName}");
            foreach (BigMesh bm in list)
            {
                // Remap active vertices cleanly so collapsed free-list holes aren't emitted
                var vertMap = new Dictionary<int, int>();
                for (int t = 0; t < bm.Tris.Count; t += 3)
                {
                    int i0 = bm.Tris[t], i1 = bm.Tris[t + 1], i2 = bm.Tris[t + 2];
                    if (i0 == i1 || i1 == i2 || i0 == i2) continue;

                    foreach (int idx in new[] { i0, i1, i2 })
                    {
                        if (vertMap.ContainsKey(idx)) continue;
                        vertMap[idx] = vertexOffset++;
                        Vec3 p = bm.Verts[idx];
                        Vec3 n = bm.Normals[idx];
                        Vec2 uv = bm.Uvs[idx];
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "v {0:F5} {1:F5} {2:F5}", p.X, p.Y, p.Z));
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vn {0:F5} {1:F5} {2:F5}", n.X, n.Y, n.Z));
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "vt {0:F5} {1:F5}", uv.X, uv.Y));
                    }

                    int o0 = vertMap[i0], o1 = vertMap[i1], o2 = vertMap[i2];
                    sb.AppendLine($"f {o0}/{o0}/{o0} {o1}/{o1}/{o1} {o2}/{o2}/{o2}");
                }
            }
        }

        File.WriteAllText(filePath, sb.ToString());
    }
}
