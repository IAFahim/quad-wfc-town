using System;
using System.Collections.Generic;

namespace QuadWfcTown;

public static class PropConstants
{
    public const float ByteToAngle = 360f / 256f; // 1.40625 deg
    public const float AngleToByte = 256f / 360f; // 0.711111
    public const float ChunkSize = 2.0f;
    public const float ChunkHalfSize = 1.0f;
    public const float ChunkInvSize = 0.5f;
}

public readonly record struct PropPlacement(
    string PropName,
    Vec3 LocalPos01,
    Vec3 Scale,
    byte RotationByte,
    byte CornerIndex,
    int PriorityAdd,
    bool IsWireAnchor = false);

/// <summary>
/// Runtime placed prop instance participating in spatial overlap suppression (PropNode).
/// </summary>
public sealed class PropNode
{
    public int Id { get; }
    public string PropName { get; }
    public Vec3 WorldPos { get; }
    public Vec3 Scale { get; }
    public float YawDeg { get; }
    public float Radius { get; }
    public int Priority { get; }
    public int HideCount { get; set; }
    public bool IsVisible => HideCount == 0;
    public bool IsWireAnchor { get; }
    public DualQube OwnerQube { get; }
    public List<PropNode> Overlaps { get; } = new();

    public PropNode(
        int id,
        string propName,
        Vec3 worldPos,
        Vec3 scale,
        float yawDeg,
        float radius,
        int priority,
        bool isWireAnchor,
        DualQube ownerQube)
    {
        Id = id;
        PropName = propName;
        WorldPos = worldPos;
        Scale = scale;
        YawDeg = yawDeg;
        Radius = radius;
        Priority = priority;
        IsWireAnchor = isWireAnchor;
        OwnerQube = ownerQube;
    }
}

/// <summary>
/// Catenary clothesline / festival bunting wire spawned between nearby PropWireAnchor pairs.
/// </summary>
public readonly record struct PropWireLink(
    PropNode AnchorA,
    PropNode AnchorB,
    IReadOnlyList<Vec3> CatenaryPoints);

/// <summary>
/// Spatial hash chunked prop manager (2.0m cells), priority-based overlap hiding,
/// deterministic transform jitter (PropTransformer), and catenary PropWire linking.
/// </summary>
public sealed class PropPlacer
{
    private readonly Dictionary<Int3, List<PropNode>> _chunks = new();
    private int _nextId = 1;

    public List<PropNode> AllProps { get; } = new();
    public List<PropWireLink> Wires { get; } = new();

    public static Int3 WorldToChunk(Vec3 pos) => new(
        (int)MathF.Floor(pos.X * PropConstants.ChunkInvSize),
        (int)MathF.Floor(pos.Y * PropConstants.ChunkInvSize),
        (int)MathF.Floor(pos.Z * PropConstants.ChunkInvSize));

    public void RebuildForQubes(ModuleLibrary library, IReadOnlyList<DualQube> qubes)
    {
        _chunks.Clear();
        AllProps.Clear();
        Wires.Clear();
        _nextId = 1;

        foreach (DualQube q in qubes)
        {
            if (q.CollapsedModule is { IsEmpty: false } structural)
            {
                WfcModule mod = library.Modules[structural.ModuleIndex];
                foreach (PropPlacement pp in mod.PropPlacements)
                    PlaceProp(q, pp, Orientation.UprightOrientations[structural.OrientationIndex]);
            }

            if (q.CollapsedDecor is { IsEmpty: false } decor)
            {
                WfcDecorModule dm = library.DecorModules[decor.ModuleIndex];
                foreach (PropPlacement pp in dm.PropPlacements)
                    PlaceProp(q, pp, Orientation.UprightOrientations[decor.OrientationIndex]);
            }
        }

        ResolveOverlaps();
        BuildWires();
    }

    private void PlaceProp(DualQube q, PropPlacement pp, Orientation orientation)
    {
        Vec3 oriented01 = orientation.ApplyPoint01(pp.LocalPos01);
        Vec4 ts = ModuleBuilder.GetTs(oriented01);
        Vec3 worldPos = ModuleBuilder.MultiplyPoint(q.Square, ts, oriented01.Y, q.Height * ModuleBuilder.FloorHeightScale);

        // Apply deterministic PropTransformer jitter
        float jx = (SpatialHash.Hash01(q.Square.Id, q.Height, _nextId, 11) - 0.5f) * 0.04f;
        float jz = (SpatialHash.Hash01(q.Square.Id, q.Height, _nextId, 23) - 0.5f) * 0.04f;
        worldPos += new Vec3(jx, 0f, jz);

        float yawDeg = pp.RotationByte * PropConstants.ByteToAngle + orientation.RotationSteps * 90f;
        float radius = pp.IsWireAnchor ? 0.15f : 0.35f;
        int priority = pp.PriorityAdd + (int)(SpatialHash.Hash3(q.Square.Id, q.Height, _nextId) & 7);

        var node = new PropNode(
            _nextId++,
            pp.PropName,
            worldPos,
            pp.Scale,
            yawDeg % 360f,
            radius,
            priority,
            pp.IsWireAnchor,
            q);

        AllProps.Add(node);
        Int3 chunk = WorldToChunk(worldPos);
        if (!_chunks.TryGetValue(chunk, out var list))
        {
            list = new List<PropNode>();
            _chunks[chunk] = list;
        }
        list.Add(node);
    }

    private void ResolveOverlaps()
    {
        foreach (PropNode a in AllProps)
        {
            Int3 c = WorldToChunk(a.WorldPos);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!_chunks.TryGetValue(new Int3(c.X + dx, c.Y + dy, c.Z + dz), out var bucket))
                    continue;

                foreach (PropNode b in bucket)
                {
                    if (b.Id <= a.Id || a.IsWireAnchor || b.IsWireAnchor)
                        continue;

                    float minDist = a.Radius + b.Radius;
                    if ((a.WorldPos - b.WorldPos).LengthSq < minDist * minDist)
                    {
                        a.Overlaps.Add(b);
                        b.Overlaps.Add(a);

                        // Higher priority suppresses lower priority (tie broken by lower ID)
                        if (a.Priority > b.Priority || (a.Priority == b.Priority && a.Id < b.Id))
                            b.HideCount++;
                        else
                            a.HideCount++;
                    }
                }
            }
        }
    }

    private void BuildWires()
    {
        var paired = new HashSet<int>();
        for (int i = 0; i < AllProps.Count; i++)
        {
            PropNode a = AllProps[i];
            if (!a.IsWireAnchor || !a.IsVisible || paired.Contains(a.Id))
                continue;

            PropNode? best = null;
            float bestDistSq = 4.5f * 4.5f;

            for (int j = i + 1; j < AllProps.Count; j++)
            {
                PropNode b = AllProps[j];
                if (!b.IsWireAnchor || !b.IsVisible || paired.Contains(b.Id))
                    continue;
                if (MathF.Abs(a.WorldPos.Y - b.WorldPos.Y) > 0.75f)
                    continue;

                float dSq = (b.WorldPos - a.WorldPos).LengthSq;
                if (dSq > 0.6f * 0.6f && dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = b;
                }
            }

            if (best is null) continue;
            paired.Add(a.Id);
            paired.Add(best.Id);

            // Sample catenary sag curve across 7 points
            var pts = new Vec3[7];
            float sag = MathF.Sqrt(bestDistSq) * 0.12f;
            for (int s = 0; s < pts.Length; s++)
            {
                float t = s / (float)(pts.Length - 1);
                Vec3 linear = Vec3.Lerp(a.WorldPos, best.WorldPos, t);
                float drop = 4f * t * (1f - t) * sag;
                pts[s] = new Vec3(linear.X, linear.Y - drop, linear.Z);
            }
            Wires.Add(new PropWireLink(a, best, pts));
        }
    }
}

/// <summary>
/// Starter ModuleLibrary generator reproducing core architectural rules:
/// - Water, Seawalls, Enclosed Grass Courtyards vs Open Cobblestone Plazas
/// - Stilts over water, multi-color divider seams, solid walls, pitched roofs, tower spires
/// - Overhanging Arches (over empty air with adjacent pier) vs Floating Island Trusses + Propellers
/// - Pass 2 Decor (Chimneys, Spires, Window Boxes) with overlap suppression
/// </summary>
public static class StarterModuleSet
{
    private enum CoarseCorner { Empty, Water, Ground, Solid }

    private static CoarseCorner ToCoarse(byte raw) => raw switch
    {
        (byte)VoxelType.Empty => CoarseCorner.Empty,
        (byte)VoxelType.Water => CoarseCorner.Water,
        (byte)VoxelType.Ground => CoarseCorner.Ground,
        _ => CoarseCorner.Solid
    };

    private static string EdgeTag(CoarseCorner bs, CoarseCorner be, CoarseCorner ts, CoarseCorner te, string mode) =>
        $"{(int)bs}{(int)be}{(int)ts}{(int)te}:{mode}";

    public static ModuleLibrary BuildStarterLibrary()
    {
        var lib = new ModuleLibrary();

        // Register Pass 2 Decor modules
        int dNone = AddDecor(lib, "Decor_None", 0, "None");
        int dChimney = AddDecor(lib, "Decor_Chimney", -5, "RoofFeature", BuildChimneyMesh());
        int dSpire = AddDecor(lib, "Decor_SpireTip", -8, "RoofFeature", BuildSpireMesh());
        int dBalcony = AddDecor(lib, "Decor_WindowBox", -3, "WallFeature", BuildWindowBoxMesh(),
            new PropPlacement("ItalianAnchor", new Vec3(0.5f, 0.5f, 0.0f), Vec3.One, 0, 0, 10, IsWireAnchor: true));
        lib.DecorOverlaps.Add((dChimney, dChimney));
        lib.DecorOverlaps.Add((dChimney, dSpire));
        lib.DecorOverlaps.Add((dBalcony, dBalcony));

        // 1. Register all height == 0 patterns: bottom {Water(17), Ground(15)}^4 x top {Empty(18), Color0(0)}^4
        for (int bMask = 0; bMask < 16; bMask++)
        for (int tMask = 0; tMask < 16; tMask++)
        {
            ByteQube pat = MakeHeight0Pattern(bMask, tMask);

            if (bMask == 0 && tMask == 0)
            {
                // Pure Water
                var mesh = new ModuleMesh("Water", MaterialType.Water, 0);
                mesh.AddQuad(
                    new Vec3(-0.5f, 0f, -0.5f), new Vec3(-0.5f, 0f, 0.5f),
                    new Vec3(0.5f, 0f, 0.5f), new Vec3(0.5f, 0f, -0.5f),
                    Vec3.Up, concavity: 255);
                var sp = BuildSideProfile(lib, pat, _ => "Open", v4: "Base", v5: "Air");
                AddStructural(lib, pat, "Ocean_Water", 0, sp, new[] { (mesh, 0) });
                continue;
            }

            if (bMask == 15 && tMask == 0)
            {
                // All Ground, Empty Top -> Two competing modules:
                // (a) Enclosed Grass Garden (cost -10, requires Enclosed mode on all 4 ground edges)
                var grassMesh = new ModuleMesh("Plants", MaterialType.Ground, 0);
                AddBox(grassMesh, -0.5f, 0f, -0.5f, 0.5f, 0.12f, 0.5f);
                var grassSp = BuildSideProfile(lib, pat, _ => "Enclosed", v4: "Base", v5: "Air");
                AddStructural(lib, pat, "Courtyard_Grass", -10, grassSp, new[] { (grassMesh, 0) },
                    props: new[] { new PropPlacement("LawnFlowers_0", new Vec3(0.5f, 0.12f, 0.5f), Vec3.One, 0, 0, 5) });

                // (b) Open Cobblestone Plaza (cost 0, requires Open mode on all 4 ground edges)
                var cobbleMesh = new ModuleMesh("Ground", MaterialType.Ground, 0);
                AddBox(cobbleMesh, -0.5f, 0f, -0.5f, 0.5f, 0.1f, 0.5f);
                var cobbleSp = BuildSideProfile(lib, pat, _ => "Open", v4: "Base", v5: "Air");
                AddStructural(lib, pat, "Courtyard_Cobble", 0, cobbleSp, new[] { (cobbleMesh, 0) },
                    props: new[] { new PropPlacement("Bench", new Vec3(0.5f, 0.1f, 0.5f), Vec3.One, 64, 0, 2) });
                continue;
            }

            if (tMask == 0)
            {
                // Mixed Ground + Water -> Seawall! Ground edges emit Open mode so seawalls turn adjacent yards into cobbles.
                var mesh = BuildMarchingGroundOrSolidMesh("Ground", MaterialType.Ground, bMask, 0.15f);
                var sp = BuildSideProfile(lib, pat, _ => "Open", v4: "Base", v5: "Air");
                AddStructural(lib, pat, $"Seawall_{bMask}", 0, sp, new[] { (mesh, 0) },
                    props: (bMask == 3 || bMask == 6 || bMask == 9 || bMask == 12)
                        ? new[] { new PropPlacement("SeasideLadder", new Vec3(0.5f, 0.15f, 0.5f), Vec3.One, 0, 0, 4) }
                        : null);
                continue;
            }

            // Height == 0 with building corners on top (tMask > 0): Foundation / Stilts!
            // If bottom has water (bMask != 15), emit stilts/dock supports; otherwise stone plinth.
            var meshes = new List<(ModuleMesh, int)>();
            if (bMask > 0)
                meshes.Add((BuildMarchingGroundOrSolidMesh("Ground", MaterialType.Ground, bMask, 0.15f), 0));
            else
            {
                // Water surface + wooden/stone stilts supporting building corners above
                var waterM = new ModuleMesh("Water", MaterialType.Water, 0);
                waterM.AddQuad(
                    new Vec3(-0.5f, 0f, -0.5f), new Vec3(-0.5f, 0f, 0.5f),
                    new Vec3(0.5f, 0f, 0.5f), new Vec3(0.5f, 0f, -0.5f), Vec3.Up);
                meshes.Add((waterM, 0));

                var stiltM = new ModuleMesh("Prop", MaterialType.None, 0);
                AddCornerPillars(stiltM, tMask, 0f, 1.0f, 0.08f);
                meshes.Add((stiltM, 0));
            }

            // Building foundation rise connecting tMask up into H=1
            AddSolidWallSubmeshes(meshes, tMask, 0.15f, 1.0f, "Ground");

            // Identify which horizontal sides have (G,G,E,E) so they can face either Open OR Enclosed yards!
            var ggEeSides = new List<int>();
            for (int s = 0; s < 4; s++)
            {
                int c0 = s, c1 = (s + 1) & 3;
                if (((bMask >> c0) & 1) == 1 && ((bMask >> c1) & 1) == 1 &&
                    ((tMask >> c0) & 1) == 0 && ((tMask >> c1) & 1) == 0)
                    ggEeSides.Add(s);
            }

            int modeCombos = 1 << ggEeSides.Count;
            for (int combo = 0; combo < modeCombos; combo++)
            {
                int enclosedBits = 0;
                var sideModeMap = new string[4];
                for (int s = 0; s < 4; s++) sideModeMap[s] = "Open";
                for (int gi = 0; gi < ggEeSides.Count; gi++)
                {
                    if (((combo >> gi) & 1) != 0)
                    {
                        sideModeMap[ggEeSides[gi]] = "Enclosed";
                        enclosedBits++;
                    }
                }

                string v5 = tMask == 15 ? "FullSolid" : $"SolidMask_{tMask}";
                var sp = BuildSideProfile(lib, pat, s => sideModeMap[s], v4: "Base", v5: v5);
                // Slightly prefer Enclosed on wall-backed courtyard edges so enclosed yards grow grass
                int cost = -enclosedBits;
                AddStructural(lib, pat, $"Foundation_{bMask}_{tMask}_{combo}", cost, sp, meshes,
                    props: tMask == 3 || tMask == 6 || tMask == 9 || tMask == 12
                        ? new[] { new PropPlacement("Door_0", new Vec3(0.5f, 0.15f, 0.5f), Vec3.One, 0, 0, 8) }
                        : null);
            }
        }

        // 2. Register all height >= 1 patterns: bottom {Empty(18), Color0(0)}^4 x top {Empty(18), Color0(0)}^4
        for (int bMask = 0; bMask < 16; bMask++)
        for (int tMask = 0; tMask < 16; tMask++)
        {
            ByteQube pat = MakeHeightNPattern(bMask, tMask);

            if (bMask == 0 && tMask == 0)
            {
                // Empty Qube: standard empty air
                var sp = BuildSideProfile(lib, pat, _ => "Open", v4: "Air", v5: "Air");
                AddStructural(lib, pat, "Air_Empty", 0, sp, Array.Empty<(ModuleMesh, int)>());
                continue;
            }

            if (bMask == 0 && tMask > 0)
            {
                // Directly underneath an overhanging or floating solid floor (bottom Empty, top Solid)!
                string v5 = tMask == 15 ? "FullSolid" : $"SolidMask_{tMask}";

                // Option A: Stone Arch / Bracket (cost -8, requires a real solid pier on pierSide!)
                // Uses SetHorizontalWithMirrors so reflection flips (c0, c1) left-to-right while keeping NeedPier in Get0.
                var archMesh = new ModuleMesh("Ground", MaterialType.None, 0);
                AddArchBracketMesh(archMesh, tMask);
                for (int pierSide = 0; pierSide < 4; pierSide++)
                {
                    var archSp = BuildSideProfile(lib, pat, _ => "Open", v4: "Air", v5: v5);
                    int c0 = pierSide, c1 = (pierSide + 1) & 3;
                    CoarseCorner tc0 = ToCoarse(pat[4 + c0]);
                    CoarseCorner tc1 = ToCoarse(pat[4 + c1]);
                    ushort needPier = lib.InternSideTag(EdgeTag(CoarseCorner.Empty, CoarseCorner.Empty, tc0, tc1, "NeedPier"));
                    ushort needPierMirror = lib.InternSideTag(EdgeTag(CoarseCorner.Empty, CoarseCorner.Empty, tc1, tc0, "NeedPier"));
                    lib.RequiresNeighborProfiles.Add(needPier);
                    lib.RequiresNeighborProfiles.Add(needPierMirror);
                    archSp.SetHorizontalWithMirrors(pierSide, needPier, archSp.Get1(pierSide), needPierMirror, archSp.Get0(pierSide));
                    AddStructural(lib, pat, $"Overhang_Arch_{tMask}_{pierSide}", -8, archSp, new[] { (archMesh, 0) });
                }

                // Option B: Floating-Island Truss + Propeller (used when surrounded by open empty air on all sides)
                var trussMesh = new ModuleMesh("Prop", MaterialType.None, 0);
                AddCornerPillars(trussMesh, tMask, 0.5f, 1.0f, 0.1f);
                var trussSp = BuildSideProfile(lib, pat, _ => "Open", v4: "Air", v5: v5);
                AddStructural(lib, pat, $"Floating_Truss_{tMask}", 4, trussSp, new[] { (trussMesh, 0) },
                    props: new[] { new PropPlacement("Propeller_Left", new Vec3(0.5f, 0.45f, 0.5f), Vec3.One, 0, 0, 12) });
                continue;
            }

            // Solid bottom (bMask > 0)
            string v4Tag = bMask == 15 ? "FullSolid" : $"SolidMask_{bMask}";
            string v5Tag = tMask == 0 ? "Air" : (tMask == 15 ? "FullSolid" : $"SolidMask_{tMask}");

            var houseMeshes = new List<(ModuleMesh, int)>();
            if (bMask == 15 && tMask == 15)
            {
                // Fully enclosed masonry interior -> zero exposed triangles!
                var sp = BuildSideProfile(lib, pat, _ => "Open", v4: v4Tag, v5: v5Tag);
                AddStructural(lib, pat, "Interior_Void", 0, sp, houseMeshes);
                continue;
            }

            // Extruded walls for bottom solid corners
            AddSolidWallSubmeshes(houseMeshes, bMask, 0f, 1.0f, "House");

            // Add pitched or spire roof wherever bottom is solid but top is empty!
            int roofMask = bMask & ~tMask;
            var decorRefs = new List<OrientedModule> { new(dNone, 0, true) };
            var props = new List<PropPlacement>();

            if (roofMask > 0)
            {
                var roofMesh = new ModuleMesh("Roof", MaterialType.None, 0);
                if (PopCount(roofMask) == 1 && bMask == roofMask)
                {
                    // Single isolated tower corner -> Spire Roof + optional SpireTip decor
                    AddTowerSpireRoof(roofMesh, roofMask);
                    decorRefs.Add(new OrientedModule(dSpire, 0, true));
                }
                else
                {
                    AddPitchedOrFlatRoof(roofMesh, roofMask);
                    decorRefs.Add(new OrientedModule(dChimney, 0, true));
                }
                houseMeshes.Add((roofMesh, 0));
            }

            if (bMask != 15 && bMask != 0)
            {
                props.Add(new PropPlacement("Window_1x1", new Vec3(0.5f, 0.5f, 0.5f), Vec3.One, 0, 0, 6));
                props.Add(new PropPlacement("WallLanternLight", new Vec3(0.18f, 0.65f, 0.18f), Vec3.One, 0, 0, 4));
                decorRefs.Add(new OrientedModule(dBalcony, 0, true));
            }

            // On any horizontal side whose bottom edge is (Empty, Empty), this House Qube can border an Overhang_Arch
            // and offer NeedPier in Get1 while emitting Open in Get0!
            var emptyBottomSides = new List<int>();
            for (int ps = 0; ps < 4; ps++)
            {
                int c0 = ps, c1 = (ps + 1) & 3;
                if (((bMask >> c0) & 1) == 0 && ((bMask >> c1) & 1) == 0)
                    emptyBottomSides.Add(ps);
            }

            var wallSp = BuildSideProfile(lib, pat, _ => "Open", v4: v4Tag, v5: v5Tag);
            int archCombos = 1 << emptyBottomSides.Count;
            for (int combo = 0; combo < archCombos; combo++)
            {
                var pierSp = wallSp;
                int pierCount = 0;
                for (int ei = 0; ei < emptyBottomSides.Count; ei++)
                {
                    if (((combo >> ei) & 1) == 0) continue;
                    int ps = emptyBottomSides[ei];
                    int c0 = ps, c1 = (ps + 1) & 3;
                    CoarseCorner tc0 = ToCoarse(pat[4 + c0]);
                    CoarseCorner tc1 = ToCoarse(pat[4 + c1]);
                    ushort givePier = lib.InternSideTag(EdgeTag(CoarseCorner.Empty, CoarseCorner.Empty, tc1, tc0, "NeedPier"));
                    ushort givePierMirror = lib.InternSideTag(EdgeTag(CoarseCorner.Empty, CoarseCorner.Empty, tc0, tc1, "NeedPier"));
                    pierSp.SetHorizontalWithMirrors(ps, pierSp.Get0(ps), givePier, pierSp.Get1(ps), givePierMirror);
                    pierCount++;
                }
                string suffix = pierCount == 0 ? "" : $"_ArchPier_{combo}";
                AddStructural(lib, pat, $"House_{bMask}_{tMask}{suffix}", -pierCount, pierSp, houseMeshes, decorRefs, props);
            }

            // Also register a multi-color divider-wall variant when adjacent corners differ (cantTouchOtherColor)
            if (PopCount(bMask) >= 2)
            {
                ByteQube multiPat = pat;
                for (int c = 0; c < 4; c++)
                {
                    if (((bMask >> c) & 1) == 0) continue;
                    if (c % 2 == 1) multiPat[c] = 1; // second paint color
                }
                if (multiPat != pat)
                {
                    var seamMesh = new ModuleMesh("HouseOutline", MaterialType.None, 0);
                    AddBox(seamMesh, -0.04f, 0f, -0.48f, 0.04f, 1.0f, 0.48f);
                    var multiMeshes = new List<(ModuleMesh, int)>(houseMeshes) { (seamMesh, 0) };
                    AddStructural(lib, multiPat, $"House_MultiColor_{bMask}_{tMask}", -1, wallSp, multiMeshes, decorRefs, props);
                }
            }
        }

        // 3. Also register fully-Any interior Qube (all 8 corners occluded -> ByteQube.Any)
        {
            var spAny = BuildSideProfile(lib, ByteQube.Any, _ => "Open", v4: "FullSolid", v5: "FullSolid");
            AddStructural(lib, ByteQube.Any, "Occluded_Any_Interior", 0, spAny, Array.Empty<(ModuleMesh, int)>());
        }

        return lib;
    }

    private static ByteQube MakeHeight0Pattern(int bMask, int tMask)
    {
        ByteQube q = default;
        for (int c = 0; c < 4; c++)
        {
            q[c] = ((bMask >> c) & 1) != 0 ? (byte)VoxelType.Ground : (byte)VoxelType.Water;
            q[4 + c] = ((tMask >> c) & 1) != 0 ? (byte)0 : (byte)VoxelType.Empty;
        }
        return q;
    }

    private static ByteQube MakeHeightNPattern(int bMask, int tMask)
    {
        ByteQube q = default;
        for (int c = 0; c < 4; c++)
        {
            q[c] = ((bMask >> c) & 1) != 0 ? (byte)0 : (byte)VoxelType.Empty;
            q[4 + c] = ((tMask >> c) & 1) != 0 ? (byte)0 : (byte)VoxelType.Empty;
        }
        return q;
    }

    private static SideProfile BuildSideProfile(
        ModuleLibrary lib,
        ByteQube pat,
        Func<int, string> getEdgeMode,
        string v4,
        string v5)
    {
        var sp = new SideProfile();
        for (int s = 0; s < 4; s++)
        {
            int c0 = s, c1 = (s + 1) & 3;
            CoarseCorner bs = ToCoarse(pat[c0]);
            CoarseCorner be = ToCoarse(pat[c1]);
            CoarseCorner ts = ToCoarse(pat[4 + c0]);
            CoarseCorner te = ToCoarse(pat[4 + c1]);
            string mode = getEdgeMode(s);

            ushort f0 = lib.InternSideTag(EdgeTag(bs, be, ts, te, mode));
            ushort f1 = lib.InternSideTag(EdgeTag(be, bs, te, ts, mode));
            sp.SetHorizontal(s, f0, f1);
        }
        sp.SetVertical(4, lib.InternSideTag("V:" + v4));
        sp.SetVertical(5, lib.InternSideTag("V:" + v5));
        return sp;
    }

    private static void AddStructural(
        ModuleLibrary lib,
        ByteQube rawPattern,
        string name,
        int cost,
        SideProfile canonicalSides,
        IReadOnlyList<(ModuleMesh, int)> meshes,
        IReadOnlyList<OrientedModule>? decors = null,
        IReadOnlyList<PropPlacement>? props = null)
    {
        int idx = lib.Modules.Count;
        var mod = new WfcModule(idx, name, cost, canonicalSides);
        mod.Meshes.AddRange(meshes);
        if (decors is not null) mod.DecorModules.AddRange(decors);
        if (props is not null) mod.PropPlacements.AddRange(props);
        lib.Modules.Add(mod);

        ByteQube norm = rawPattern.MarkHiddenCornersAmbiguous().GetIndexedMaterials();
        lib.RegisterModuleForPattern(mod, norm);

        // Also register un-ambiguous raw version if hidden corners collapsed to Any,
        // ensuring partially-occluded neighbor configurations resolve cleanly.
        if (norm != rawPattern)
            lib.RegisterModuleForPattern(mod, rawPattern.GetIndexedMaterials());
    }

    private static int AddDecor(
        ModuleLibrary lib,
        string name,
        int cost,
        string overlapTag,
        ModuleMesh? mesh = null,
        params PropPlacement[] props)
    {
        int idx = lib.DecorModules.Count;
        var dm = new WfcDecorModule(idx, name, cost, overlapTag);
        if (mesh is not null) dm.Meshes.Add((mesh, 0));
        dm.PropPlacements.AddRange(props);
        lib.DecorModules.Add(dm);
        return idx;
    }

    private static int PopCount(int mask)
    {
        int c = 0;
        for (int i = 0; i < 4; i++) if (((mask >> i) & 1) != 0) c++;
        return c;
    }

    // ---- Procedural Unit-Cube Geometry Builders ----

    private static readonly Vec2[] CornerOffsets =
    {
        new(-0.5f, -0.5f), new(0.5f, -0.5f), new(0.5f, 0.5f), new(-0.5f, 0.5f)
    };

    private static ModuleMesh BuildMarchingGroundOrSolidMesh(string matName, MaterialType matType, int mask, float height)
    {
        var mesh = new ModuleMesh(matName, matType, 0);
        for (int c = 0; c < 4; c++)
        {
            if (((mask >> c) & 1) == 0) continue;
            Vec2 o = CornerOffsets[c];
            float x0 = MathF.Min(0f, o.X), x1 = MathF.Max(0f, o.X);
            float z0 = MathF.Min(0f, o.Y), z1 = MathF.Max(0f, o.Y);
            AddBox(mesh, x0, 0f, z0, x1, height, z1);
        }
        return mesh;
    }

    private static void AddSolidWallSubmeshes(List<(ModuleMesh, int)> list, int mask, float y0, float y1, string matName)
    {
        for (int c = 0; c < 4; c++)
        {
            if (((mask >> c) & 1) == 0) continue;
            var mesh = new ModuleMesh(matName, MaterialType.None, (byte)c);
            Vec2 o = CornerOffsets[c];
            // Inset slightly (0.46 instead of 0.50) around corner quadrant for crisp architectural silhouette
            float x0 = o.X < 0 ? -0.46f : 0f;
            float x1 = o.X < 0 ? 0f : 0.46f;
            float z0 = o.Y < 0 ? -0.46f : 0f;
            float z1 = o.Y < 0 ? 0f : 0.46f;
            AddBox(mesh, x0, y0, z0, x1, y1, z1, concavity: 220);
            list.Add((mesh, 0));
        }
    }

    private static void AddCornerPillars(ModuleMesh mesh, int mask, float y0, float y1, float halfThick)
    {
        for (int c = 0; c < 4; c++)
        {
            if (((mask >> c) & 1) == 0) continue;
            Vec2 p = CornerOffsets[c] * 0.6f;
            AddBox(mesh, p.X - halfThick, y0, p.Y - halfThick, p.X + halfThick, y1, p.Y + halfThick);
        }
    }

    private static void AddPitchedOrFlatRoof(ModuleMesh mesh, int mask)
    {
        for (int c = 0; c < 4; c++)
        {
            if (((mask >> c) & 1) == 0) continue;
            Vec2 o = CornerOffsets[c];
            float x0 = o.X < 0 ? -0.50f : 0f;
            float x1 = o.X < 0 ? 0f : 0.50f;
            float z0 = o.Y < 0 ? -0.50f : 0f;
            float z1 = o.Y < 0 ? 0f : 0.50f;
            // Stepped terracotta roof slope rising toward center
            AddBox(mesh, x0, 0.92f, z0, x1, 1.05f, z1, concavity: 240);
            AddBox(mesh, x0 * 0.6f, 1.05f, z0 * 0.6f, x1 * 0.6f, 1.22f, z1 * 0.6f, concavity: 255);
        }
    }

    private static void AddTowerSpireRoof(ModuleMesh mesh, int mask)
    {
        for (int c = 0; c < 4; c++)
        {
            if (((mask >> c) & 1) == 0) continue;
            Vec2 p = CornerOffsets[c] * 0.5f;
            AddBox(mesh, p.X - 0.28f, 0.95f, p.Y - 0.28f, p.X + 0.28f, 1.20f, p.Y + 0.28f);
            AddBox(mesh, p.X - 0.16f, 1.20f, p.Y - 0.16f, p.X + 0.16f, 1.48f, p.Y + 0.16f);
        }
    }

    private static void AddArchBracketMesh(ModuleMesh mesh, int topMask)
    {
        for (int c = 0; c < 4; c++)
        {
            if (((topMask >> c) & 1) == 0) continue;
            Vec2 o = CornerOffsets[c] * 0.5f;
            AddBox(mesh, o.X - 0.22f, 0.72f, o.Y - 0.22f, o.X + 0.22f, 1.00f, o.Y + 0.22f);
            AddBox(mesh, o.X - 0.12f, 0.35f, o.Y - 0.12f, o.X + 0.12f, 0.72f, o.Y + 0.12f);
        }
    }

    private static ModuleMesh BuildChimneyMesh()
    {
        var mesh = new ModuleMesh("Prop", MaterialType.None, 0);
        AddBox(mesh, -0.10f, 1.15f, -0.10f, 0.10f, 1.48f, 0.10f);
        return mesh;
    }

    private static ModuleMesh BuildSpireMesh()
    {
        var mesh = new ModuleMesh("Prop", MaterialType.None, 0);
        AddBox(mesh, -0.05f, 1.45f, -0.05f, 0.05f, 1.78f, 0.05f);
        return mesh;
    }

    private static ModuleMesh BuildWindowBoxMesh()
    {
        var mesh = new ModuleMesh("Plants", MaterialType.None, 0);
        AddBox(mesh, -0.18f, 0.35f, -0.52f, 0.18f, 0.48f, -0.42f);
        return mesh;
    }

    /// <summary>Emits 6 CCW right-handed faces of an axis-aligned box in unit-cube space.</summary>
    private static void AddBox(
        ModuleMesh mesh,
        float x0, float y0, float z0,
        float x1, float y1, float z1,
        byte concavity = 255)
    {
        // +Y top (CCW looking from +Y down: x0,z0 -> x0,z1 -> x1,z1 -> x1,z0)
        mesh.AddQuad(new(x0, y1, z0), new(x0, y1, z1), new(x1, y1, z1), new(x1, y1, z0), new(0, 1, 0), concavity);
        // -Y bottom (CCW looking from -Y up: x0,z0 -> x1,z0 -> x1,z1 -> x0,z1)
        mesh.AddQuad(new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1), new(0, -1, 0), concavity);
        // -Z front (CCW looking from -Z toward origin: x0,y0 -> x0,y1 -> x1,y1 -> x1,y0)
        mesh.AddQuad(new(x0, y0, z0), new(x0, y1, z0), new(x1, y1, z0), new(x1, y0, z0), new(0, 0, -1), concavity);
        // +Z back (CCW looking from +Z toward origin: x1,y0 -> x1,y1 -> x0,y1 -> x0,y0)
        mesh.AddQuad(new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1), new(x0, y0, z1), new(0, 0, 1), concavity);
        // -X left (CCW looking from -X toward origin: x0,y0 -> x0,y0,z1 -> x0,y1,z1 -> x0,y1,z0)
        mesh.AddQuad(new(x0, y0, z1), new(x0, y1, z1), new(x0, y1, z0), new(x0, y0, z0), new(-1, 0, 0), concavity);
        // +X right (CCW looking from +X toward origin: x1,y0,z0 -> x1,y1,z0 -> x1,y1,z1 -> x1,y0,z1)
        mesh.AddQuad(new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), new(x1, y0, z1), new(1, 0, 0), concavity);
    }
}
