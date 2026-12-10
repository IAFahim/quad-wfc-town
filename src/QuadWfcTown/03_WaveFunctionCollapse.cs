using System;
using System.Collections.Generic;

namespace QuadWfcTown;

/// <summary>
/// Represents one of the 8 upright D4 orientations (4 horizontal 90-deg rotations x 2 mirror flips).
/// Mirrors Orientation and ModuleMath orientation lookup tables.
/// </summary>
public sealed class Orientation
{
    public int Index { get; }
    public int RotationSteps { get; } // 0..3 CCW 90-degree steps
    public bool Inverted { get; }     // true when mirrored along local X (flips triangle winding!)

    /// <summary>CornerForward[localCorner] = worldCorner in 0..7.</summary>
    public int[] CornerForward { get; } = new int[8];

    /// <summary>CornerInverse[worldCorner] = localCorner in 0..7.</summary>
    public int[] CornerInverse { get; } = new int[8];

    /// <summary>SideForward[localSide] = worldSide in 0..5.</summary>
    public int[] SideForward { get; } = new int[6];

    /// <summary>SideInverse[worldSide] = localSide in 0..5.</summary>
    public int[] SideInverse { get; } = new int[6];

    public static readonly Orientation[] UprightOrientations = new Orientation[8];
    private static readonly int[,] MulLookup = new int[8, 8];
    private static readonly int[] InverseLookup = new int[8];

    static Orientation()
    {
        for (int i = 0; i < 8; i++)
            UprightOrientations[i] = new Orientation(i, i & 3, (i & 4) != 0);

        // Build exact D4 Cayley multiplication and inverse tables directly from geometric action
        for (int a = 0; a < 8; a++)
        {
            for (int b = 0; b < 8; b++)
            {
                int match = -1;
                for (int cand = 0; cand < 8; cand++)
                {
                    bool same = true;
                    for (int c = 0; c < 8; c++)
                    {
                        int composed = UprightOrientations[a].CornerForward[UprightOrientations[b].CornerForward[c]];
                        if (UprightOrientations[cand].CornerForward[c] != composed)
                        {
                            same = false;
                            break;
                        }
                    }
                    if (same)
                    {
                        match = cand;
                        break;
                    }
                }
                MulLookup[a, b] = match;
                if (match == 0)
                    InverseLookup[a] = b;
            }
        }
    }

    private Orientation(int index, int rotSteps, bool inverted)
    {
        Index = index;
        RotationSteps = rotSteps;
        Inverted = inverted;

        for (int c = 0; c < 8; c++)
        {
            int wc = ComputeTransformedCorner(c, rotSteps, inverted);
            CornerForward[c] = wc;
            CornerInverse[wc] = c;
        }

        // Map horizontal sides 0..3 by seeing where edge (c_s -> c_{(s+1)%4}) lands
        for (int s = 0; s < 4; s++)
        {
            int cA = CornerForward[s];
            int cB = CornerForward[(s + 1) & 3];
            // If not inverted, edge goes cA -> cB; if inverted, edge reverses cB -> cA
            int ws = inverted ? cB : cA;
            SideForward[s] = ws;
            SideInverse[ws] = s;
        }
        SideForward[4] = 4; SideInverse[4] = 4;
        SideForward[5] = 5; SideInverse[5] = 5;
    }

    private static int ComputeTransformedCorner(int localCorner, int rotSteps, bool inverted)
    {
        int cx = (localCorner == 1 || localCorner == 2 || localCorner == 5 || localCorner == 6) ? 1 : 0;
        int cz = (localCorner == 2 || localCorner == 3 || localCorner == 6 || localCorner == 7) ? 1 : 0;
        int cy = localCorner >= 4 ? 1 : 0;

        if (inverted) cx = 1 - cx;

        for (int r = 0; r < rotSteps; r++)
            (cx, cz) = (1 - cz, cx);

        int bottomIdx = (cx, cz) switch
        {
            (0, 0) => 0,
            (1, 0) => 1,
            (1, 1) => 2,
            (0, 1) => 3,
            _ => 0
        };
        return cy == 0 ? bottomIdx : bottomIdx + 4;
    }

    /// <summary>Transforms a point inside normalized unit cube [0, 1]^3.</summary>
    public Vec3 ApplyPoint01(Vec3 p)
    {
        float x = p.X - 0.5f;
        float z = p.Z - 0.5f;
        if (Inverted) x = -x;
        for (int r = 0; r < RotationSteps; r++)
            (x, z) = (-z, x);
        return new Vec3(x + 0.5f, p.Y, z + 0.5f);
    }

    /// <summary>Transforms a direction vector (normal / tangent).</summary>
    public Vec3 ApplyVector(Vec3 v)
    {
        float x = v.X;
        float z = v.Z;
        if (Inverted) x = -x;
        for (int r = 0; r < RotationSteps; r++)
            (x, z) = (-z, x);
        return new Vec3(x, v.Y, z);
    }

    /// <summary>Rotates/mirrors an 8-corner ByteQube by this orientation.</summary>
    public ByteQube ApplyToByteQube(ByteQube src)
    {
        ByteQube dst = default;
        for (int c = 0; c < 8; c++)
            dst[CornerForward[c]] = src[c];
        return dst;
    }

    /// <summary>
    /// Step C of canonical ByteQube lookup: finds the lexicographically smallest upright
    /// ByteQube under D4 symmetry and outputs canonicalToWorldOrientation (the inverse
    /// transform needed to bring canonical candidates back to world orientation).
    /// </summary>
    public static void GetOptimalOrientation(
        ByteQube worldQube,
        out ByteQube canonicalKey,
        out int canonicalToWorldOrientation)
    {
        canonicalKey = worldQube;
        int bestWorldToCanonical = 0;

        for (int o = 1; o < 8; o++)
        {
            ByteQube candidate = UprightOrientations[o].ApplyToByteQube(worldQube);
            if (candidate.CompareTo(canonicalKey) < 0)
            {
                canonicalKey = candidate;
                bestWorldToCanonical = o;
            }
        }

        canonicalToWorldOrientation = Invert(bestWorldToCanonical);
    }

    public static int Multiply(int outerIndex, int innerIndex) => MulLookup[outerIndex, innerIndex];
    public static int Invert(int index) => InverseLookup[index];
}

/// <summary>
/// Handed 6-face boundary compatibility signature (SideProfile):
/// 4 horizontal sides each store an ordered pair (V0, V1) because opposing edges run in
/// opposite directions; vertical sides store V4 (bottom) and V5 (top).
/// Neighbor compatibility across horizontal edge: A.Get0(sideA) == B.Get1(sideB).
/// </summary>
public struct SideProfile
{
    public ushort V00, V01;
    public ushort V10, V11;
    public ushort V20, V21;
    public ushort V30, V31;
    public ushort V4, V5;

    // Per-side mirror table: defaults to swapping (v1, v0), or overridden explicitly
    // for asymmetric directional constraints (e.g. NeedPier) where left-right geometry flips
    // under reflection without swapping outward/inward roles.
    public ushort M00, M01, M10, M11, M20, M21, M30, M31;

    public readonly ushort Get0(int side) => side switch
    {
        0 => V00, 1 => V10, 2 => V20, 3 => V30,
        4 => V4, 5 => V5,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    public readonly ushort Get1(int side) => side switch
    {
        0 => V01, 1 => V11, 2 => V21, 3 => V31,
        4 => V4, 5 => V5,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    private readonly ushort GetM0(int side) => side switch
    {
        0 => M00, 1 => M10, 2 => M20, 3 => M30,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    private readonly ushort GetM1(int side) => side switch
    {
        0 => M01, 1 => M11, 2 => M21, 3 => M31,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    public void SetHorizontal(int side, ushort v0, ushort v1) =>
        SetHorizontalWithMirrors(side, v0, v1, v1, v0);

    public void SetHorizontalWithMirrors(int side, ushort v0, ushort v1, ushort m0, ushort m1)
    {
        switch (side)
        {
            case 0: V00 = v0; V01 = v1; M00 = m0; M01 = m1; break;
            case 1: V10 = v0; V11 = v1; M10 = m0; M11 = m1; break;
            case 2: V20 = v0; V21 = v1; M20 = m0; M21 = m1; break;
            case 3: V30 = v0; V31 = v1; M30 = m0; M31 = m1; break;
            default: throw new ArgumentOutOfRangeException(nameof(side));
        }
    }

    public void SetVertical(int side, ushort v)
    {
        if (side == 4) V4 = v;
        else if (side == 5) V5 = v;
        else throw new ArgumentOutOfRangeException(nameof(side));
    }

    /// <summary>Transforms this SideProfile by D4 orientation (rotates sides and mirrors handed profiles if inverted).</summary>
    public readonly SideProfile Transform(Orientation orientation)
    {
        SideProfile dst = new() { V4 = V4, V5 = V5 };
        for (int localSide = 0; localSide < 4; localSide++)
        {
            int worldSide = orientation.SideForward[localSide];
            if (orientation.Inverted)
                dst.SetHorizontal(worldSide, GetM0(localSide), GetM1(localSide));
            else
                dst.SetHorizontal(worldSide, Get0(localSide), Get1(localSide));
        }
        return dst;
    }
}

public readonly record struct OrientedModule(int ModuleIndex, int OrientationIndex, bool IsDecor)
{
    public static readonly OrientedModule Empty = new(-1, 0, false);
    public bool IsEmpty => ModuleIndex < 0;
}

public readonly record struct OrientedModuleCandidate(
    OrientedModule Module,
    SideProfile WorldSides,
    int Cost);

/// <summary>Structural module definition in ModuleLibrary.</summary>
public sealed class WfcModule
{
    public int Index { get; }
    public string Name { get; }
    public int Cost { get; set; }
    public SideProfile CanonicalSides { get; }
    public List<(ModuleMesh Mesh, int LocalOrientation)> Meshes { get; } = new();
    public List<PropPlacement> PropPlacements { get; } = new();
    public List<OrientedModule> DecorModules { get; } = new();

    public WfcModule(int index, string name, int cost, SideProfile canonicalSides)
    {
        Index = index;
        Name = name;
        Cost = cost;
        CanonicalSides = canonicalSides;
    }
}

/// <summary>Secondary decor module definition (chimneys, dormers, balconies, spires).</summary>
public sealed class WfcDecorModule
{
    public int Index { get; }
    public string Name { get; }
    public int Cost { get; set; }
    public string OverlapTag { get; }
    public List<(ModuleMesh Mesh, int LocalOrientation)> Meshes { get; } = new();
    public List<PropPlacement> PropPlacements { get; } = new();

    public WfcDecorModule(int index, string name, int cost, string overlapTag)
    {
        Index = index;
        Name = name;
        Cost = cost;
        OverlapTag = overlapTag;
    }
}

/// <summary>
/// Runtime module catalog keyed by canonical ByteQube (CornerLookup).
/// </summary>
public sealed class ModuleLibrary
{
    public List<WfcModule> Modules { get; } = new();
    public List<WfcDecorModule> DecorModules { get; } = new();
    public Dictionary<ByteQube, List<OrientedModule>> CornerDict { get; } = new();
    public HashSet<(int A, int B)> DecorOverlaps { get; } = new();
    public Dictionary<string, ushort> SideProfileIds { get; } = new();
    public HashSet<ushort> RequiresNeighborProfiles { get; } = new();

    public ushort InternSideTag(string tag)
    {
        if (SideProfileIds.TryGetValue(tag, out ushort id))
            return id;
        id = (ushort)SideProfileIds.Count;
        SideProfileIds[tag] = id;
        return id;
    }

    /// <summary>Registers a module across all 8 D4 orientations so normalized ByteQube lookups always find it.</summary>
    public void RegisterModuleForPattern(WfcModule module, ByteQube canonicalPattern)
    {
        // Generate canonical variants for each D4 orientation of this pattern
        var seen = new HashSet<(ByteQube, int)>();
        for (int o = 0; o < 8; o++)
        {
            Orientation orient = Orientation.UprightOrientations[o];
            ByteQube worldView = orient.ApplyToByteQube(canonicalPattern);
            Orientation.GetOptimalOrientation(worldView, out ByteQube optKey, out int canonToWorld);
            int localInOpt = Orientation.Multiply(Orientation.Invert(canonToWorld), o);

            if (!seen.Add((optKey, localInOpt)))
                continue;

            if (!CornerDict.TryGetValue(optKey, out var list))
            {
                list = new List<OrientedModule>();
                CornerDict[optKey] = list;
            }
            list.Add(new OrientedModule(module.Index, localInOpt, false));
        }
    }

    public List<OrientedModuleCandidate> LookupCandidates(DualQube qube)
    {
        ByteQube normalized = qube.CornerValues
            .MarkHiddenCornersAmbiguous()
            .GetIndexedMaterials();

        Orientation.GetOptimalOrientation(normalized, out ByteQube canonicalKey, out int optOrient);

        if (!CornerDict.TryGetValue(canonicalKey, out List<OrientedModule>? list))
        {
            // Fallback for multi-color combinations without an explicit custom CornerLookup entry:
            // collapse user paint indices (0..14) -> 0 while preserving Ground(15)/Any(16)/Water(17)/Empty(18).
            ByteQube structuralNorm = normalized;
            for (int c = 0; c < 8; c++)
            {
                if (structuralNorm[c] < VoxelConstants.VoxelMaterialCount)
                    structuralNorm[c] = 0;
            }
            Orientation.GetOptimalOrientation(structuralNorm, out canonicalKey, out optOrient);
            CornerDict.TryGetValue(canonicalKey, out list);
        }

        qube.CanonicalKey = canonicalKey;
        qube.OptimalOrientationIndex = optOrient;

        var result = new List<OrientedModuleCandidate>();
        if (list is null)
            return result;

        foreach (OrientedModule cand in list)
        {
            WfcModule mod = Modules[cand.ModuleIndex];
            int combinedOrient = Orientation.Multiply(optOrient, cand.OrientationIndex);
            SideProfile worldSides = mod.CanonicalSides.Transform(Orientation.UprightOrientations[combinedOrient]);
            result.Add(new OrientedModuleCandidate(
                new OrientedModule(mod.Index, combinedOrient, false),
                worldSides,
                mod.Cost));
        }
        return result;
    }
}

/// <summary>
/// Two-Pass WFC Solver architecture:
/// - Pass 1 (Structural): Arc-consistency propagation using handed SideProfile (A.Get0(s) == B.Get1(otherS))
///   + lowest-cost collapse with deterministic spatial hash tie-breaking.
/// - Pass 2 (Decor): Chooses compatible secondary DecorModules while enforcing DecorOverlaps exclusions.
/// </summary>
public sealed class TwoPassWfcSolver
{
    public bool Solve(ModuleLibrary library, IReadOnlyList<DualQube> qubes, out string? contradiction)
    {
        contradiction = null;

        // 1. Fill possibilities for every active Qube
        foreach (DualQube q in qubes)
        {
            q.PossibleModules.Clear();
            foreach (var cand in library.LookupCandidates(q))
            {
                bool boundaryOk = true;
                for (int s = 0; s < 4; s++)
                {
                    if (q.Relations[s].Qube is null && library.RequiresNeighborProfiles.Contains(cand.WorldSides.Get0(s)))
                    {
                        boundaryOk = false;
                        break;
                    }
                }
                if (boundaryOk)
                    q.PossibleModules.Add(cand);
            }
            q.CollapsedModule = null;
            q.CollapsedDecor = null;

            if (q.PossibleModules.Count == 0)
            {
                contradiction = $"No modules registered for canonical ByteQube {q.CanonicalKey} (raw={q.CornerValues}) at H={q.Height}.";
                return false;
            }
        }

        // 2. Pass 1: Propagate arc-consistency & collapse lowest-entropy / lowest-cost Qubes
        if (!PropagateAll(qubes, out contradiction))
            return false;

        while (true)
        {
            DualQube? next = PickNextToCollapse(qubes);
            if (next is null) break;

            // Choose lowest-cost candidate with small deterministic spatial tie-break
            OrientedModuleCandidate chosen = PickBestCandidate(next);
            next.PossibleModules.Clear();
            next.PossibleModules.Add(chosen);
            next.CollapsedModule = chosen.Module;

            if (!PropagateFrom(next, out contradiction))
                return false;
        }

        // Record final structural choice on already-singleton Qubes
        foreach (DualQube q in qubes)
            q.CollapsedModule ??= q.PossibleModules[0].Module;

        // 3. Pass 2: Decor WFC (select DecorModule per Qube without violating DecorOverlaps)
        foreach (DualQube q in qubes)
        {
            WfcModule structural = library.Modules[q.CollapsedModule!.Value.ModuleIndex];
            if (structural.DecorModules.Count == 0)
            {
                q.CollapsedDecor = OrientedModule.Empty;
                continue;
            }

            OrientedModule bestDecor = OrientedModule.Empty;
            int bestScore = int.MaxValue;

            foreach (OrientedModule decorRef in structural.DecorModules)
            {
                WfcDecorModule dm = library.DecorModules[decorRef.ModuleIndex];
                if (HasNeighborDecorOverlap(library, q, dm.Index))
                    continue;

                int combinedOrient = Orientation.Multiply(q.CollapsedModule.Value.OrientationIndex, decorRef.OrientationIndex);
                int tieBreak = (int)(SpatialHash.Hash3(q.Square.Id, q.Height, dm.Index, 7) & 3);
                int score = dm.Cost * 4 + tieBreak;
                if (score < bestScore)
                {
                    bestScore = score;
                    bestDecor = new OrientedModule(dm.Index, combinedOrient, true);
                }
            }

            q.CollapsedDecor = bestDecor;
        }

        return true;
    }

    private static bool PropagateAll(IReadOnlyList<DualQube> qubes, out string? contradiction)
    {
        var queue = new Queue<DualQube>(qubes);
        var inQueue = new HashSet<DualQube>(qubes);
        return RunPropagationQueue(queue, inQueue, out contradiction);
    }

    private static bool PropagateFrom(DualQube start, out string? contradiction)
    {
        var queue = new Queue<DualQube>();
        var inQueue = new HashSet<DualQube>();
        queue.Enqueue(start);
        inQueue.Add(start);
        return RunPropagationQueue(queue, inQueue, out contradiction);
    }

    private static bool RunPropagationQueue(
        Queue<DualQube> queue,
        HashSet<DualQube> inQueue,
        out string? contradiction)
    {
        contradiction = null;

        while (queue.Count > 0)
        {
            DualQube q = queue.Dequeue();
            inQueue.Remove(q);

            for (int side = 0; side < 6; side++)
            {
                QubeRelation rel = q.Relations[side];
                if (rel.Qube is not { } neighbor)
                    continue;

                bool isHorizontal = side < 4;
                // Enforce full AC-3 arc consistency on both directions of the shared face:
                //   q.Get0(side) == neighbor.Get1(otherSide)  AND  q.Get1(side) == neighbor.Get0(otherSide)
                var supportedOut = new HashSet<ushort>();
                var supportedIn = new HashSet<ushort>();
                foreach (var c in q.PossibleModules)
                {
                    supportedOut.Add(c.WorldSides.Get0(side));
                    if (isHorizontal)
                        supportedIn.Add(c.WorldSides.Get1(side));
                }

                int before = neighbor.PossibleModules.Count;
                for (int i = neighbor.PossibleModules.Count - 1; i >= 0; i--)
                {
                    var nCand = neighbor.PossibleModules[i];
                    if (isHorizontal)
                    {
                        ushort nIn = nCand.WorldSides.Get1(rel.IndexInOther);
                        ushort nOut = nCand.WorldSides.Get0(rel.IndexInOther);
                        if (!supportedOut.Contains(nIn) || !supportedIn.Contains(nOut))
                            neighbor.PossibleModules.RemoveAt(i);
                    }
                    else
                    {
                        ushort nVert = nCand.WorldSides.Get0(rel.IndexInOther);
                        if (!supportedOut.Contains(nVert))
                            neighbor.PossibleModules.RemoveAt(i);
                    }
                }

                if (neighbor.PossibleModules.Count == 0)
                {
                    contradiction = $"WFC contradiction on Square={neighbor.Square.Id} H={neighbor.Height} from Qube Square={q.Square.Id} side={side}.";
                    return false;
                }

                if (neighbor.PossibleModules.Count < before && inQueue.Add(neighbor))
                    queue.Enqueue(neighbor);
            }
        }

        return true;
    }

    private static DualQube? PickNextToCollapse(IReadOnlyList<DualQube> qubes)
    {
        DualQube? best = null;
        int bestCount = int.MaxValue;
        int bestMinCost = int.MaxValue;

        foreach (DualQube q in qubes)
        {
            if (q.CollapsedModule is not null || q.PossibleModules.Count <= 1)
                continue;

            int minCost = int.MaxValue;
            foreach (var c in q.PossibleModules)
                if (c.Cost < minCost) minCost = c.Cost;

            if (q.PossibleModules.Count < bestCount ||
                (q.PossibleModules.Count == bestCount && minCost < bestMinCost))
            {
                best = q;
                bestCount = q.PossibleModules.Count;
                bestMinCost = minCost;
            }
        }
        return best;
    }

    private static OrientedModuleCandidate PickBestCandidate(DualQube q)
    {
        OrientedModuleCandidate best = q.PossibleModules[0];
        int bestScore = int.MaxValue;

        foreach (var cand in q.PossibleModules)
        {
            int jitter = (int)(SpatialHash.Hash3(q.Square.Id, q.Height, cand.Module.ModuleIndex) & 1);
            int score = cand.Cost * 2 + jitter;
            if (score < bestScore)
            {
                bestScore = score;
                best = cand;
            }
        }
        return best;
    }

    private static bool HasNeighborDecorOverlap(ModuleLibrary library, DualQube q, int decorIndex)
    {
        for (int s = 0; s < 4; s++)
        {
            if (q.Relations[s].Qube is not { } nq || nq.CollapsedDecor is not { IsEmpty: false } nd)
                continue;

            var key = decorIndex <= nd.ModuleIndex
                ? (decorIndex, nd.ModuleIndex)
                : (nd.ModuleIndex, decorIndex);
            if (library.DecorOverlaps.Contains(key))
                return true;
        }
        return false;
    }

    /// <summary>Verifies 100% SideProfile reciprocity across every adjacent Qube pair.</summary>
    public static bool VerifyNeighborConsistency(ModuleLibrary library, IReadOnlyList<DualQube> qubes, out string? error)
    {
        error = null;
        foreach (DualQube q in qubes)
        {
            if (q.CollapsedModule is not { IsEmpty: false } om)
            {
                error = $"Uncollapsed Qube at Square={q.Square.Id} H={q.Height}.";
                return false;
            }

            SideProfile spA = library.Modules[om.ModuleIndex].CanonicalSides
                .Transform(Orientation.UprightOrientations[om.OrientationIndex]);

            for (int side = 0; side < 6; side++)
            {
                QubeRelation rel = q.Relations[side];
                if (rel.Qube is not { } nq || nq.CollapsedModule is not { IsEmpty: false } nom)
                    continue;

                SideProfile spB = library.Modules[nom.ModuleIndex].CanonicalSides
                    .Transform(Orientation.UprightOrientations[nom.OrientationIndex]);

                ushort pA = spA.Get0(side);
                ushort pB = side < 4 ? spB.Get1(rel.IndexInOther) : spB.Get0(rel.IndexInOther);
                if (pA != pB)
                {
                    error = $"SideProfile mismatch between Qube({q.Square.Id},{q.Height}) side {side}={pA} and Qube({nq.Square.Id},{nq.Height}) side {rel.IndexInOther}={pB}.";
                    return false;
                }
            }
        }
        return true;
    }
}
