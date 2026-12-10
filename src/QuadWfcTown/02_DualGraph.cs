using System;
using System.Collections.Generic;

namespace QuadWfcTown;

/// <summary>
/// VoxelType byte enum used for DualQube corners.
/// 0..14 = 15 paint palette colors; 15 = Ground; 16 = Any; 17 = Water; 18 = Empty.
/// </summary>
public enum VoxelType : byte
{
    Red = 0,
    Green = 1,
    Blue = 2,
    Yellow = 3,
    Color4 = 4,
    Color5 = 5,
    Color6 = 6,
    Color7 = 7,
    Color8 = 8,
    Color9 = 9,
    Color10 = 10,
    Color11 = 11,
    Color12 = 12,
    Color13 = 13,
    Color14 = 14,
    Ground = 15,
    Any = 16,
    Water = 17,
    Empty = 18
}

public enum MaterialType : byte
{
    None = 0,
    Ground = 1,
    Dirt = 2,
    Water = 3
}

public enum CornerState : byte
{
    Unknown = 0,
    Outside = 1,
    Inside = 2
}

public static class VoxelConstants
{
    public const int VoxelMaterialCount = 15;
    public const int UniqueOrientationCount = 48;
    public const int UprightOrientationCount = 8;
    public const float ArbitraryGroundOffset = 0.2f;
    public const float ArbitraryWaterOffset = -0.1f;

    public const int MaxHeightMin = 64;
    public const int MaxHeightMax = 256;
    public const int BorderExtentMin = 256;
    public const int BorderExtentMax = 512;
    public const int GenExtent = 96;
}

/// <summary>
/// 8-byte representation of the 2x2x2 corners of a DualQube.
/// Corner layout:
///   Bottom (y=0): 0=(0,0,0), 1=(1,0,0), 2=(1,0,1), 3=(0,0,1)
///   Top    (y=1): 4=(0,1,0), 5=(1,1,0), 6=(1,1,1), 7=(0,1,1)
/// </summary>
public struct ByteQube : IEquatable<ByteQube>, IComparable<ByteQube>
{
    public byte V0, V1, V2, V3, V4, V5, V6, V7;

    public ByteQube(byte fillValue) => V0 = V1 = V2 = V3 = V4 = V5 = V6 = V7 = fillValue;

    public ByteQube(byte v0, byte v1, byte v2, byte v3, byte v4, byte v5, byte v6, byte v7)
    {
        V0 = v0; V1 = v1; V2 = v2; V3 = v3;
        V4 = v4; V5 = v5; V6 = v6; V7 = v7;
    }

    public static readonly ByteQube Empty = new((byte)VoxelType.Empty);
    public static readonly ByteQube Any = new((byte)VoxelType.Any);
    public static readonly ByteQube Ground = new((byte)VoxelType.Ground);

    public byte this[int i]
    {
        readonly get => i switch
        {
            0 => V0, 1 => V1, 2 => V2, 3 => V3,
            4 => V4, 5 => V5, 6 => V6, 7 => V7,
            _ => throw new ArgumentOutOfRangeException(nameof(i))
        };
        set
        {
            switch (i)
            {
                case 0: V0 = value; break;
                case 1: V1 = value; break;
                case 2: V2 = value; break;
                case 3: V3 = value; break;
                case 4: V4 = value; break;
                case 5: V5 = value; break;
                case 6: V6 = value; break;
                case 7: V7 = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(i));
            }
        }
    }

    public readonly bool IsAllEmpty =>
        V0 == (byte)VoxelType.Empty && V1 == (byte)VoxelType.Empty &&
        V2 == (byte)VoxelType.Empty && V3 == (byte)VoxelType.Empty &&
        V4 == (byte)VoxelType.Empty && V5 == (byte)VoxelType.Empty &&
        V6 == (byte)VoxelType.Empty && V7 == (byte)VoxelType.Empty;

    /// <summary>
    /// Step A of canonical normalization (ModuleMath.MarkHiddenCornersAmbigous):
    /// If corner i and all 3 of its axial neighbors inside the 2x2x2 cube are non-Empty,
    /// that corner is occluded inside solid geometry and becomes VoxelType.Any (16).
    /// </summary>
    public readonly ByteQube MarkHiddenCornersAmbiguous()
    {
        ByteQube result = this;
        const byte empty = (byte)VoxelType.Empty;
        const byte water = (byte)VoxelType.Water;
        for (int i = 0; i < 8; i++)
        {
            byte self = this[i];
            // Only paint colors (< 15) occlude to Any; Ground(15), Water(17), Empty(18) stay explicit.
            if (self >= VoxelConstants.VoxelMaterialCount) continue;
            // In cyclic corner layout (0..3 bottom, 4..7 top):
            //   X-neighbor = i ^ 1, Z-neighbor = i ^ 3, Y-neighbor = i ^ 4
            byte nx = this[i ^ 1], nz = this[i ^ 3], ny = this[i ^ 4];
            if (nx != empty && nx != water &&
                nz != empty && nz != water &&
                ny != empty && ny != water)
                result[i] = (byte)VoxelType.Any;
        }
        return result;
    }

    /// <summary>
    /// Step B of canonical normalization (ModuleMath.GetIndexedMaterials):
    /// Remaps user paint colors (&lt; 15) to sequential local IDs 0, 1, 2... in order
    /// of first appearance, while preserving Ground(15), Any(16), Water(17), Empty(18).
    /// </summary>
    public readonly ByteQube GetIndexedMaterials()
    {
        ByteQube result = this;
        byte nextIndex = 0;
        byte mappedMask = 0;

        for (int i = 0; i < 8; i++)
        {
            if ((mappedMask & (1 << i)) != 0) continue;
            byte val = this[i];
            if (val >= VoxelConstants.VoxelMaterialCount) continue;

            result[i] = nextIndex;
            mappedMask |= (byte)(1 << i);

            for (int j = i + 1; j < 8; j++)
            {
                if ((mappedMask & (1 << j)) == 0 && this[j] == val)
                {
                    result[j] = nextIndex;
                    mappedMask |= (byte)(1 << j);
                }
            }
            nextIndex++;
        }
        return result;
    }

    public readonly int CompareTo(ByteQube other)
    {
        int c;
        if ((c = V0.CompareTo(other.V0)) != 0) return c;
        if ((c = V1.CompareTo(other.V1)) != 0) return c;
        if ((c = V2.CompareTo(other.V2)) != 0) return c;
        if ((c = V3.CompareTo(other.V3)) != 0) return c;
        if ((c = V4.CompareTo(other.V4)) != 0) return c;
        if ((c = V5.CompareTo(other.V5)) != 0) return c;
        if ((c = V6.CompareTo(other.V6)) != 0) return c;
        return V7.CompareTo(other.V7);
    }

    public readonly bool Equals(ByteQube other) =>
        V0 == other.V0 && V1 == other.V1 && V2 == other.V2 && V3 == other.V3 &&
        V4 == other.V4 && V5 == other.V5 && V6 == other.V6 && V7 == other.V7;

    public override readonly bool Equals(object? obj) => obj is ByteQube other && Equals(other);

    public override readonly int GetHashCode()
    {
        HashCode hc = new();
        hc.Add(V0); hc.Add(V1); hc.Add(V2); hc.Add(V3);
        hc.Add(V4); hc.Add(V5); hc.Add(V6); hc.Add(V7);
        return hc.ToHashCode();
    }

    public static bool operator ==(ByteQube a, ByteQube b) => a.Equals(b);
    public static bool operator !=(ByteQube a, ByteQube b) => !a.Equals(b);

    public override readonly string ToString() =>
        $"[{V0},{V1},{V2},{V3} | {V4},{V5},{V6},{V7}]";
}

/// <summary>
/// A vertical column at a primal vertex where the user places/removes/paints voxels by integer height.
/// </summary>
public sealed class DualCorner
{
    public int Id { get; }
    public Vec2 PlanePos { get; }
    public List<DualSquare> IncidentSquares { get; } = new();
    public SortedDictionary<int, VoxelType> Voxels { get; } = new();

    public DualCorner(int id, Vec2 planePos)
    {
        Id = id;
        PlanePos = planePos;
    }

    public VoxelType GetVoxelAt(int height)
    {
        if (Voxels.TryGetValue(height, out VoxelType vt))
            return vt;
        return height == 0 ? VoxelType.Water : VoxelType.Empty;
    }
}

public readonly record struct SquareRelation(DualSquare? Neighbor, int IndexInOther);

/// <summary>
/// Dual cell centered over a single primal Quad, storing its 4 corners, 4 neighbor edge links
/// (carrying indexInOther across irregular/rotated seams), and 4 precomputed corner coordinate frames m0..m3.
/// </summary>
public sealed class DualSquare
{
    public int Id { get; }
    public DualCorner[] Corners { get; } // [c0, c1, c2, c3]
    public SquareRelation[] Relations { get; } = new SquareRelation[4];
    public Mat4x4[] CornerFrames { get; } = new Mat4x4[4]; // m0..m3
    public Dictionary<int, DualQube> QubesByHeight { get; } = new();
    public Vec2 Center { get; }

    public DualSquare(int id, DualCorner c0, DualCorner c1, DualCorner c2, DualCorner c3)
    {
        Id = id;
        Corners = new[] { c0, c1, c2, c3 };
        Vec2 p0 = c0.PlanePos, p1 = c1.PlanePos, p2 = c2.PlanePos, p3 = c3.PlanePos;
        Center = 0.25f * (p0 + p1 + p2 + p3);

        // Precompute the 4 local corner coordinate frames m0..m3:
        //   Col0 = local +X edge, Col1 = Up (0,1,0), Col2 = local +Z edge, Col3 = corner pos (x, 0, z)
        Vec3 e01 = new(p1.X - p0.X, 0f, p1.Y - p0.Y);
        Vec3 e32 = new(p2.X - p3.X, 0f, p2.Y - p3.Y);
        Vec3 e03 = new(p3.X - p0.X, 0f, p3.Y - p0.Y);
        Vec3 e12 = new(p2.X - p1.X, 0f, p2.Y - p1.Y);

        CornerFrames[0] = new Mat4x4(e01, Vec3.Up, e03, new Vec3(p0.X, 0f, p0.Y));
        CornerFrames[1] = new Mat4x4(e01, Vec3.Up, e12, new Vec3(p1.X, 0f, p1.Y));
        CornerFrames[2] = new Mat4x4(e32, Vec3.Up, e12, new Vec3(p2.X, 0f, p2.Y));
        CornerFrames[3] = new Mat4x4(e32, Vec3.Up, e03, new Vec3(p3.X, 0f, p3.Y));
    }

    public (int A, int B) GetEdgeCorners(int side) =>
        (Corners[side].Id, Corners[(side + 1) & 3].Id);
}

public readonly record struct QubeRelation(DualQube? Qube, int IndexInOther);

/// <summary>
/// A 2x2x2 dual-cell voxel slice over a DualSquare at height [H, H+1].
/// </summary>
public sealed class DualQube
{
    public DualSquare Square { get; }
    public int Height { get; }
    public ByteQube CornerValues;

    /// <summary>6 neighbor relations: 0..3 horizontal (with indexInOther), 4 = down, 5 = up.</summary>
    public QubeRelation[] Relations { get; } = new QubeRelation[6];

    // Runtime WFC & Mesh state
    public List<OrientedModuleCandidate> PossibleModules { get; } = new();
    public OrientedModule? CollapsedModule { get; set; }
    public OrientedModule? CollapsedDecor { get; set; }
    public List<BigMeshPart> MeshParts { get; } = new();
    public int OptimalOrientationIndex { get; set; }
    public ByteQube CanonicalKey { get; set; }

    public DualQube(DualSquare square, int height)
    {
        Square = square;
        Height = height;
        RefreshCornerValues();
    }

    public void RefreshCornerValues()
    {
        for (int i = 0; i < 4; i++)
        {
            CornerValues[i] = (byte)Square.Corners[i].GetVoxelAt(Height);
            CornerValues[4 + i] = (byte)Square.Corners[i].GetVoxelAt(Height + 1);
        }
    }
}

/// <summary>
/// Manages DualCorners, DualSquares, DualQubes, and voxel placement/removal/painting.
/// </summary>
public sealed class DualGraph
{
    private readonly record struct UndirectedEdge(int Min, int Max)
    {
        public static UndirectedEdge Make(int a, int b) => a < b ? new UndirectedEdge(a, b) : new UndirectedEdge(b, a);
    }

    public List<DualCorner> Corners { get; } = new();
    public List<DualSquare> Squares { get; } = new();
    public List<DualQube> ActiveQubes { get; } = new();
    public HashSet<DualQube> DirtyQubes { get; } = new();

    public DualGraph(QuadGridData grid)
    {
        for (int i = 0; i < grid.Vertices.Count; i++)
            Corners.Add(new DualCorner(i, grid.Vertices[i]));

        for (int qi = 0; qi < grid.Quads.Count; qi++)
        {
            var (v0, v1, v2, v3) = grid.Quads[qi];
            var sq = new DualSquare(qi, Corners[v0], Corners[v1], Corners[v2], Corners[v3]);
            Squares.Add(sq);
            Corners[v0].IncidentSquares.Add(sq);
            Corners[v1].IncidentSquares.Add(sq);
            Corners[v2].IncidentSquares.Add(sq);
            Corners[v3].IncidentSquares.Add(sq);
        }

        // Wire horizontal neighbor relations with exact indexInOther
        var edgeMap = new Dictionary<UndirectedEdge, List<(DualSquare Square, int Side)>>();
        foreach (DualSquare sq in Squares)
        {
            for (int side = 0; side < 4; side++)
            {
                var (a, b) = sq.GetEdgeCorners(side);
                var key = UndirectedEdge.Make(a, b);
                if (!edgeMap.TryGetValue(key, out var list))
                {
                    list = new List<(DualSquare, int)>(2);
                    edgeMap[key] = list;
                }
                list.Add((sq, side));
            }
        }

        foreach (var pair in edgeMap.Values)
        {
            if (pair.Count != 2) continue;
            var (sqA, sideA) = pair[0];
            var (sqB, sideB) = pair[1];
            sqA.Relations[sideA] = new SquareRelation(sqB, sideB);
            sqB.Relations[sideB] = new SquareRelation(sqA, sideA);
        }

        // Pre-instantiate base height=0 water Qubes so ocean floor exists everywhere
        foreach (DualSquare sq in Squares)
            GetOrCreateQube(sq, 0);
    }

    public void SetVoxel(int cornerId, int height, VoxelType voxelType)
    {
        if (height < 0 || height > VoxelConstants.MaxHeightMax)
            throw new ArgumentOutOfRangeException(nameof(height));

        DualCorner corner = Corners[cornerId];
        bool isDefault = (height == 0 && voxelType == VoxelType.Water) ||
                         (height > 0 && voxelType == VoxelType.Empty);

        if (isDefault)
            corner.Voxels.Remove(height);
        else
            corner.Voxels[height] = voxelType;

        // Adding/removing a voxel at `height` affects Qubes at `height - 1` (top corners 4..7)
        // and `height` (bottom corners 0..3) across all incident squares.
        foreach (DualSquare sq in corner.IncidentSquares)
        {
            if (height > 0)
            {
                var qBelow = GetOrCreateQube(sq, height - 1);
                qBelow.RefreshCornerValues();
                MarkNeighborhoodDirty(qBelow);
            }

            var qHere = GetOrCreateQube(sq, height);
            qHere.RefreshCornerValues();
            MarkNeighborhoodDirty(qHere);
        }
    }

    public DualQube GetOrCreateQube(DualSquare sq, int height)
    {
        if (sq.QubesByHeight.TryGetValue(height, out DualQube? existing))
            return existing;

        var qube = new DualQube(sq, height);
        sq.QubesByHeight[height] = qube;
        ActiveQubes.Add(qube);

        // Wire horizontal neighbors (and create neighbor qubes when needed for overhangs/arches)
        for (int side = 0; side < 4; side++)
        {
            SquareRelation sr = sq.Relations[side];
            if (sr.Neighbor is null) continue;
            if (sr.Neighbor.QubesByHeight.TryGetValue(height, out DualQube? nq))
            {
                qube.Relations[side] = new QubeRelation(nq, sr.IndexInOther);
                nq.Relations[sr.IndexInOther] = new QubeRelation(qube, side);
            }
        }

        // Wire vertical neighbors (side 4 = down, side 5 = up)
        if (height > 0 && sq.QubesByHeight.TryGetValue(height - 1, out DualQube? down))
        {
            qube.Relations[4] = new QubeRelation(down, 5);
            down.Relations[5] = new QubeRelation(qube, 4);
        }
        if (sq.QubesByHeight.TryGetValue(height + 1, out DualQube? up))
        {
            qube.Relations[5] = new QubeRelation(up, 4);
            up.Relations[4] = new QubeRelation(qube, 5);
        }

        return qube;
    }

    private void MarkNeighborhoodDirty(DualQube qube)
    {
        DirtyQubes.Add(qube);
        // Ensure horizontal and down-1/up-1 neighbors exist if non-empty so overhangs/arches/roofs can spawn
        if (!qube.CornerValues.IsAllEmpty)
        {
            for (int side = 0; side < 4; side++)
            {
                SquareRelation sr = qube.Square.Relations[side];
                if (sr.Neighbor is not null)
                    DirtyQubes.Add(GetOrCreateQube(sr.Neighbor, qube.Height));
            }
            if (qube.Height > 0)
                DirtyQubes.Add(GetOrCreateQube(qube.Square, qube.Height - 1));
            DirtyQubes.Add(GetOrCreateQube(qube.Square, qube.Height + 1));
        }

        for (int s = 0; s < 6; s++)
        {
            if (qube.Relations[s].Qube is { } neighbor)
                DirtyQubes.Add(neighbor);
        }
    }
}
