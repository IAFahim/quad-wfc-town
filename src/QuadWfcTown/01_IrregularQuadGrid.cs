using System;
using System.Collections.Generic;

namespace QuadWfcTown;

/// <summary>
/// Grid &amp; relaxation constants for GridConstants and GridGenerator.
/// </summary>
public static class GridConstants
{
    public const int HexScale = 12;
    public const float HexInvScale = 1f / 12f;
    public const int HexDistance = 72; // 6 * HexScale
    public const int CentroidScale = 32;
    public const float PlaneToHex = 8.22f;
    public const float HexToPlane = 1f / 8.22f;
    public const float BitRadius = 10.5109f;
    public const int BitExtent = 84; // 7 * HexScale
    public const int BitMeshVertCount = 300;
    public const int RelaxIterations = 255;

    /// <summary>Half-diagonal of an ideal 1x1 unit square: sqrt(2) * 0.5.</summary>
    public static readonly float IdealQuadDiagonal = MathF.Sqrt(2f) * 0.5f;
    public const float RelaxDamping = 0.4f;
}

/// <summary>
/// Axial/cube hexagon coordinate math (Os.Hex.HexMath).
/// Cube invariant: q + r + s = 0, where (q, r) = (X, Y) and s = -q - r = Z.
/// </summary>
public static class HexMath
{
    private static readonly float Sqrt3 = MathF.Sqrt(3f);

    public static Int3 GetHex3(Int2 hex2) => new(hex2.X, hex2.Y, -hex2.X - hex2.Y);
    public static Int2 GetHex2(Int3 hex3) => new(hex3.X, hex3.Y);

    /// <summary>Converts axial hex coordinates (q, r) to 2D XZ plane coordinates.</summary>
    public static Vec2 HexToPlane(Int2 hex2, float scale = 1f)
    {
        float x = scale * (Sqrt3 * hex2.X + (Sqrt3 * 0.5f) * hex2.Y);
        float z = scale * (1.5f * hex2.Y);
        return new Vec2(x, z);
    }

    public static Vec2 HexToPlane(Int3 hex3, float scale = 1f) =>
        HexToPlane(GetHex2(hex3), scale);

    /// <summary>Converts 2D XZ plane coordinates back to fractional axial hex coordinates.</summary>
    public static Vec2 PlaneToHex(Vec2 planePos, float scale = 1f)
    {
        float q = ((Sqrt3 / 3f) * planePos.X - (1f / 3f) * planePos.Y) / scale;
        float r = ((2f / 3f) * planePos.Y) / scale;
        return new Vec2(q, r);
    }

    /// <summary>Rounds fractional axial (q, r) to the nearest integer hex cell.</summary>
    public static Int2 HexRound(Vec2 fracAxial)
    {
        float q = fracAxial.X;
        float r = fracAxial.Y;
        float s = -q - r;

        int rq = (int)MathF.Round(q);
        int rr = (int)MathF.Round(r);
        int rs = (int)MathF.Round(s);

        float dq = MathF.Abs(rq - q);
        float dr = MathF.Abs(rr - r);
        float ds = MathF.Abs(rs - s);

        if (dq > dr && dq > ds)
            rq = -rr - rs;
        else if (dr > ds)
            rr = -rq - rs;

        return new Int2(rq, rr);
    }

    /// <summary>60-degree clockwise cube rotation: (q, r, s) -> (-r, -s, -q).</summary>
    public static Int3 RotateCW(Int3 h) => new(-h.Y, -h.Z, -h.X);

    /// <summary>60-degree counter-clockwise cube rotation: (q, r, s) -> (-s, -q, -r).</summary>
    public static Int3 RotateCCW(Int3 h) => new(-h.Z, -h.X, -h.Y);

    /// <summary>120-degree clockwise cube rotation (used for 3-patch HexCluster stitching).</summary>
    public static Int3 RotateCW2(Int3 h) => new(h.Z, h.X, h.Y);

    /// <summary>120-degree counter-clockwise cube rotation.</summary>
    public static Int3 RotateCCW2(Int3 h) => new(h.Y, h.Z, h.X);
}

/// <summary>
/// A relaxed planar grid of vertices and CCW quad vertex-index tuples.
/// </summary>
public sealed class QuadGridData
{
    public List<Vec2> Vertices { get; } = new();
    public List<(int V0, int V1, int V2, int V3)> Quads { get; } = new();
    public HashSet<int> BoundaryVertices { get; } = new();
}

public readonly record struct GridQualityStats(
    int VertexCount,
    int QuadCount,
    bool AllConvexAndPositiveArea,
    float MeanEdgeLength,
    float MinEdgeLength,
    float MaxEdgeLength,
    float MeanCornerAngleDeg,
    float MinCornerAngleDeg,
    float MaxCornerAngleDeg);

/// <summary>
/// Generator replicating the CustomGridPatch topology pipeline:
/// 1) Triangulate a regular hex patch
/// 2) Randomly merge adjacent triangle pairs into quads (leaving unpaired triangles)
/// 3) Subdivide all triangles into 3 quads and all quads into 4 quads -> 100% quad mesh.
/// </summary>
public static class HexPatchGenerator
{
    private readonly record struct Tri(int A, int B, int C);
    private readonly record struct QuadIdx(int A, int B, int C, int D);
    private readonly record struct EdgeKey(int Min, int Max)
    {
        public static EdgeKey Make(int u, int v) => u < v ? new EdgeKey(u, v) : new EdgeKey(v, u);
    }

    public static QuadGridData GenerateIrregularQuadPatch(int hexRadius, int seed = 42, float mergeFraction = 0.65f)
    {
        if (hexRadius < 1) throw new ArgumentOutOfRangeException(nameof(hexRadius));

        // 1. Build hex lattice vertices (using spacing 1.8 so post-subdivision quads relax cleanly near 1.0)
        float latticeSpacing = 1.15f;
        var coordToIdx = new Dictionary<Int2, int>();
        var verts = new List<Vec2>();

        int GetOrAddVert(Int2 axial)
        {
            if (coordToIdx.TryGetValue(axial, out int idx))
                return idx;
            idx = verts.Count;
            coordToIdx[axial] = idx;
            verts.Add(HexMath.HexToPlane(axial, latticeSpacing));
            return idx;
        }

        // Build regular hex grid of equilateral triangles, each strictly CCW in XZ.
        var tris = new List<Tri>();
        for (int q = -hexRadius; q <= hexRadius; q++)
        {
            int rMin = Math.Max(-hexRadius, -q - hexRadius);
            int rMax = Math.Min(hexRadius, -q + hexRadius);
            for (int r = rMin; r <= rMax; r++)
            {
                // Up-pointing triangle if neighbor (q+1, r) and (q, r+1) are inside hex
                if (IsInsideHex(q + 1, r, hexRadius) && IsInsideHex(q, r + 1, hexRadius))
                {
                    int v0 = GetOrAddVert(new Int2(q, r));
                    int v1 = GetOrAddVert(new Int2(q + 1, r));
                    int v2 = GetOrAddVert(new Int2(q, r + 1));
                    tris.Add(EnsureCcwTri(verts, v0, v1, v2));
                }

                // Down-pointing triangle if neighbor (q+1, r-1) and (q+1, r) are inside hex
                if (IsInsideHex(q + 1, r, hexRadius) && IsInsideHex(q + 1, r - 1, hexRadius))
                {
                    int v0 = GetOrAddVert(new Int2(q, r));
                    int v1 = GetOrAddVert(new Int2(q + 1, r - 1));
                    int v2 = GetOrAddVert(new Int2(q + 1, r));
                    tris.Add(EnsureCcwTri(verts, v0, v1, v2));
                }
            }
        }

        // 2. Map edges -> adjacent triangle indices and randomly merge pairs into quads.
        var edgeToTris = new Dictionary<EdgeKey, List<int>>();
        for (int ti = 0; ti < tris.Count; ti++)
        {
            Tri t = tris[ti];
            AddEdgeTri(edgeToTris, EdgeKey.Make(t.A, t.B), ti);
            AddEdgeTri(edgeToTris, EdgeKey.Make(t.B, t.C), ti);
            AddEdgeTri(edgeToTris, EdgeKey.Make(t.C, t.A), ti);
        }

        var interiorEdges = new List<EdgeKey>();
        foreach (var kv in edgeToTris)
        {
            if (kv.Value.Count == 2)
                interiorEdges.Add(kv.Key);
        }

        // Deterministic Fisher-Yates shuffle
        var rng = new Random(seed);
        for (int i = interiorEdges.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (interiorEdges[i], interiorEdges[j]) = (interiorEdges[j], interiorEdges[i]);
        }

        var consumed = new bool[tris.Count];
        var preQuads = new List<QuadIdx>();
        int targetMerges = (int)(tris.Count * 0.5f * Math.Clamp(mergeFraction, 0f, 1f));

        foreach (EdgeKey ek in interiorEdges)
        {
            if (preQuads.Count >= targetMerges) break;
            List<int> pair = edgeToTris[ek];
            int t0 = pair[0];
            int t1 = pair[1];
            if (consumed[t0] || consumed[t1]) continue;

            // Find the opposite vertex in t0 and t1 across shared edge (ek.Min, ek.Max)
            int opp0 = GetOppositeVertex(tris[t0], ek.Min, ek.Max);
            int opp1 = GetOppositeVertex(tris[t1], ek.Min, ek.Max);

            // Order quad around perimeter: (ek.Min, opp0, ek.Max, opp1) or reverse to ensure CCW
            QuadIdx qCandidate = EnsureCcwQuad(verts, ek.Min, opp0, ek.Max, opp1);
            if (!IsStrictlyConvexCcwQuad(verts, qCandidate)) continue;

            consumed[t0] = true;
            consumed[t1] = true;
            preQuads.Add(qCandidate);
        }

        var remainingTris = new List<Tri>();
        for (int ti = 0; ti < tris.Count; ti++)
        {
            if (!consumed[ti])
                remainingTris.Add(tris[ti]);
        }

        // 3. Subdivide: every remaining triangle -> 3 quads, every quad -> 4 quads.
        return SubdivideToAllQuads(verts, remainingTris, preQuads);
    }

    private static QuadGridData SubdivideToAllQuads(
        List<Vec2> srcVerts,
        List<Tri> tris,
        List<QuadIdx> quads)
    {
        var result = new QuadGridData();
        result.Vertices.AddRange(srcVerts);

        var edgeMidpointCache = new Dictionary<EdgeKey, int>();
        int GetMidpoint(int u, int v)
        {
            EdgeKey ek = EdgeKey.Make(u, v);
            if (edgeMidpointCache.TryGetValue(ek, out int midIdx))
                return midIdx;
            midIdx = result.Vertices.Count;
            result.Vertices.Add(0.5f * (result.Vertices[u] + result.Vertices[v]));
            edgeMidpointCache[ek] = midIdx;
            return midIdx;
        }

        // Track edge occurrence to identify outer boundary vertices after subdivision
        var subdividedEdgeCount = new Dictionary<EdgeKey, int>();
        void AddQuad(int v0, int v1, int v2, int v3)
        {
            QuadIdx q = EnsureCcwQuad(result.Vertices, v0, v1, v2, v3);
            result.Quads.Add((q.A, q.B, q.C, q.D));
            IncEdge(subdividedEdgeCount, EdgeKey.Make(q.A, q.B));
            IncEdge(subdividedEdgeCount, EdgeKey.Make(q.B, q.C));
            IncEdge(subdividedEdgeCount, EdgeKey.Make(q.C, q.D));
            IncEdge(subdividedEdgeCount, EdgeKey.Make(q.D, q.A));
        }

        // Triangle -> 3 quads (creating valence-3 vertex at triangle centroid)
        foreach (Tri t in tris)
        {
            int mab = GetMidpoint(t.A, t.B);
            int mbc = GetMidpoint(t.B, t.C);
            int mca = GetMidpoint(t.C, t.A);
            int center = result.Vertices.Count;
            result.Vertices.Add((result.Vertices[t.A] + result.Vertices[t.B] + result.Vertices[t.C]) / 3f);

            AddQuad(t.A, mab, center, mca);
            AddQuad(t.B, mbc, center, mab);
            AddQuad(t.C, mca, center, mbc);
        }

        // Quad -> 4 quads (creating valence-4 vertex at quad centroid)
        foreach (QuadIdx q in quads)
        {
            int mab = GetMidpoint(q.A, q.B);
            int mbc = GetMidpoint(q.B, q.C);
            int mcd = GetMidpoint(q.C, q.D);
            int mda = GetMidpoint(q.D, q.A);
            int center = result.Vertices.Count;
            result.Vertices.Add(0.25f * (result.Vertices[q.A] + result.Vertices[q.B] + result.Vertices[q.C] + result.Vertices[q.D]));

            AddQuad(q.A, mab, center, mda);
            AddQuad(q.B, mbc, center, mab);
            AddQuad(q.C, mcd, center, mbc);
            AddQuad(q.D, mda, center, mcd);
        }

        foreach (var kv in subdividedEdgeCount)
        {
            if (kv.Value == 1)
            {
                result.BoundaryVertices.Add(kv.Key.Min);
                result.BoundaryVertices.Add(kv.Key.Max);
            }
        }

        return result;
    }

    private static bool IsInsideHex(int q, int r, int radius) =>
        Math.Abs(q) <= radius && Math.Abs(r) <= radius && Math.Abs(-q - r) <= radius;

    private static void AddEdgeTri(Dictionary<EdgeKey, List<int>> dict, EdgeKey ek, int ti)
    {
        if (!dict.TryGetValue(ek, out var list))
        {
            list = new List<int>(2);
            dict[ek] = list;
        }
        list.Add(ti);
    }

    private static void IncEdge(Dictionary<EdgeKey, int> dict, EdgeKey ek) =>
        dict[ek] = dict.GetValueOrDefault(ek, 0) + 1;

    private static int GetOppositeVertex(Tri t, int u, int v)
    {
        if (t.A != u && t.A != v) return t.A;
        if (t.B != u && t.B != v) return t.B;
        return t.C;
    }

    private static Tri EnsureCcwTri(List<Vec2> verts, int a, int b, int c)
    {
        Vec2 pa = verts[a], pb = verts[b], pc = verts[c];
        float cross = (pb.X - pa.X) * (pc.Y - pa.Y) - (pb.Y - pa.Y) * (pc.X - pa.X);
        return cross >= 0f ? new Tri(a, b, c) : new Tri(a, c, b);
    }

    private static QuadIdx EnsureCcwQuad(List<Vec2> verts, int a, int b, int c, int d)
    {
        float area2 = SignedArea2(verts[a], verts[b], verts[c], verts[d]);
        return area2 >= 0f ? new QuadIdx(a, b, c, d) : new QuadIdx(a, d, c, b);
    }

    private static bool IsStrictlyConvexCcwQuad(List<Vec2> verts, QuadIdx q)
    {
        Vec2 p0 = verts[q.A], p1 = verts[q.B], p2 = verts[q.C], p3 = verts[q.D];
        return Cross2(p1 - p0, p2 - p1) > 1e-4f
            && Cross2(p2 - p1, p3 - p2) > 1e-4f
            && Cross2(p3 - p2, p0 - p3) > 1e-4f
            && Cross2(p0 - p3, p1 - p0) > 1e-4f;
    }

    public static float SignedArea2(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3) =>
        (p0.X * p1.Y - p1.X * p0.Y) +
        (p1.X * p2.Y - p2.X * p1.Y) +
        (p2.X * p3.Y - p3.X * p2.Y) +
        (p3.X * p0.Y - p0.X * p3.Y);

    private static float Cross2(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
}

/// <summary>
/// Implements the ideal-square quad relaxation algorithm
/// (GridGenerator.IterateCluster): 255 iterations pulling every quad toward a 1x1 square
/// of half-diagonal sqrt(2)/2 with damping factor 0.4.
/// </summary>
public static class QuadRelaxer
{
    public static void Relax(
        QuadGridData grid,
        int iterations = GridConstants.RelaxIterations,
        bool pinBoundary = false)
    {
        int vertCount = grid.Vertices.Count;
        var deltas = new Vec2[vertCount];
        float diag = GridConstants.IdealQuadDiagonal;

        for (int iter = 0; iter < iterations; iter++)
        {
            Array.Clear(deltas, 0, vertCount);

            for (int qi = 0; qi < grid.Quads.Count; qi++)
            {
                var (v0, v1, v2, v3) = grid.Quads[qi];
                Vec2 p0 = grid.Vertices[v0];
                Vec2 p1 = grid.Vertices[v1];
                Vec2 p2 = grid.Vertices[v2];
                Vec2 p3 = grid.Vertices[v3];

                // 1. Quad centroid
                Vec2 c = 0.25f * (p0 + p1 + p2 + p3);

                // 2. Align all 4 corner offsets onto corner 0's orientation and average
                Vec2 d = (p0 - c)
                       + (p1 - c).Rotate270()
                       + (p2 - c).Rotate180()
                       + (p3 - c).Rotate90();

                // 3. Project onto ideal unit-square circumradius sqrt(2)*0.5
                Vec2 r0 = d.Normalized() * diag;
                if (r0.LengthSq < 1e-8f)
                    r0 = new Vec2(-diag, -diag);

                // 4. Ideal square corners
                Vec2 t0 = c + r0;
                Vec2 t1 = c + r0.Rotate90();
                Vec2 t2 = c + r0.Rotate180();
                Vec2 t3 = c + r0.Rotate270();

                // 5. Accumulate displacement forces
                deltas[v0] += t0 - p0;
                deltas[v1] += t1 - p1;
                deltas[v2] += t2 - p2;
                deltas[v3] += t3 - p3;
            }

            // 6. Apply damped position step (0.4f)
            for (int vi = 0; vi < vertCount; vi++)
            {
                if (pinBoundary && grid.BoundaryVertices.Contains(vi))
                    continue;
                grid.Vertices[vi] += deltas[vi] * GridConstants.RelaxDamping;
            }
        }
    }

    /// <summary>Evaluates geometric quality (convexity, edge lengths, corner angles).</summary>
    public static GridQualityStats EvaluateQuality(QuadGridData grid)
    {
        bool allGood = true;
        float edgeSum = 0f, minEdge = float.MaxValue, maxEdge = 0f;
        float angleSum = 0f, minAngle = float.MaxValue, maxAngle = 0f;
        int edgeSamples = 0, angleSamples = 0;

        foreach (var (v0, v1, v2, v3) in grid.Quads)
        {
            Vec2[] p = { grid.Vertices[v0], grid.Vertices[v1], grid.Vertices[v2], grid.Vertices[v3] };
            if (HexPatchGenerator.SignedArea2(p[0], p[1], p[2], p[3]) <= 0f)
                allGood = false;

            for (int k = 0; k < 4; k++)
            {
                Vec2 prev = p[(k + 3) & 3];
                Vec2 curr = p[k];
                Vec2 next = p[(k + 1) & 3];

                float edgeLen = Vec2.Distance(curr, next);
                edgeSum += edgeLen;
                minEdge = MathF.Min(minEdge, edgeLen);
                maxEdge = MathF.Max(maxEdge, edgeLen);
                edgeSamples++;

                Vec2 e1 = (next - curr).Normalized();
                Vec2 e2 = (prev - curr).Normalized();
                float cross = e1.X * e2.Y - e1.Y * e2.X;
                if (cross <= 0f) allGood = false;

                float dot = Math.Clamp(Vec2.Dot(e1, e2), -1f, 1f);
                float deg = MathF.Acos(dot) * (180f / MathF.PI);
                angleSum += deg;
                minAngle = MathF.Min(minAngle, deg);
                maxAngle = MathF.Max(maxAngle, deg);
                angleSamples++;
            }
        }

        return new GridQualityStats(
            grid.Vertices.Count,
            grid.Quads.Count,
            allGood,
            edgeSum / edgeSamples,
            minEdge,
            maxEdge,
            angleSum / angleSamples,
            minAngle,
            maxAngle);
    }
}
