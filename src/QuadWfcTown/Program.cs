using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuadWfcTown;

internal static class Program
{
    public static int Main(string[] args)
    {
        Console.WriteLine("=== QuadWfcTown Engine Verification ===");

        // ------------------------------------------------------------------
        // STAGE 1: Irregular Quad Grid + Ideal-Square Relaxation
        // ------------------------------------------------------------------
        QuadGridData grid = HexPatchGenerator.GenerateIrregularQuadPatch(hexRadius: 3, seed: 2026, mergeFraction: 0.65f);
        QuadRelaxer.Relax(grid, iterations: GridConstants.RelaxIterations, pinBoundary: false);
        GridQualityStats gridStats = QuadRelaxer.EvaluateQuality(grid);

        Console.WriteLine(
            $"[Stage 1] Grid: verts={gridStats.VertexCount}, quads={gridStats.QuadCount}, " +
            $"convexCCW={gridStats.AllConvexAndPositiveArea}, " +
            $"meanEdge={gridStats.MeanEdgeLength:F3} (range {gridStats.MinEdgeLength:F3}..{gridStats.MaxEdgeLength:F3}), " +
            $"meanAngle={gridStats.MeanCornerAngleDeg:F1} deg");

        Assert(gridStats.AllConvexAndPositiveArea, "All relaxed quads must be strictly convex and CCW.");
        Assert(gridStats.MeanEdgeLength is > 0.85f and < 1.15f, "Relaxed mean quad edge length should converge near 1.0.");

        // ------------------------------------------------------------------
        // STAGE 2: Dual Graph + Relation6 + Sample Town Construction
        // ------------------------------------------------------------------
        var graph = new DualGraph(grid);

        int linkedEdges = 0;
        foreach (DualSquare sq in graph.Squares)
        {
            for (int s = 0; s < 4; s++)
            {
                SquareRelation rel = sq.Relations[s];
                if (rel.Neighbor is null) continue;
                SquareRelation back = rel.Neighbor.Relations[rel.IndexInOther];
                Assert(ReferenceEquals(back.Neighbor, sq) && back.IndexInOther == s,
                    "DualSquare Relation reciprocity failed.");
                linkedEdges++;
            }
        }

        var enclosedInner = new List<DualCorner>();
        var wallRing = new List<DualCorner>();
        var openPlaza = new List<DualCorner>();
        var floatingIsland = new List<DualCorner>();

        foreach (DualCorner c in graph.Corners)
        {
            float r = c.PlanePos.Length;
            if (r < 1.35f)
            {
                enclosedInner.Add(c);
                graph.SetVoxel(c.Id, 0, VoxelType.Ground);
            }
            else if (r < 2.85f)
            {
                wallRing.Add(c);
                graph.SetVoxel(c.Id, 0, VoxelType.Ground);
                VoxelType paint = c.PlanePos.X >= 0 ? VoxelType.Red : VoxelType.Color10;
                graph.SetVoxel(c.Id, 1, paint);
                if (c.PlanePos.X > 0.6f && c.PlanePos.Y > 0.4f)
                    graph.SetVoxel(c.Id, 2, VoxelType.Yellow);
            }
            else if (r < 4.5f && c.PlanePos.X > 0.2f)
            {
                openPlaza.Add(c);
                graph.SetVoxel(c.Id, 0, VoxelType.Ground);
                if (c.PlanePos.X > 1.8f && c.PlanePos.X < 3.4f && c.PlanePos.Y > 0.4f && c.PlanePos.Y < 1.8f)
                    graph.SetVoxel(c.Id, 2, VoxelType.Yellow);
            }
            else if (c.PlanePos.X < -3.6f && MathF.Abs(c.PlanePos.Y) < 0.9f)
            {
                floatingIsland.Add(c);
                graph.SetVoxel(c.Id, 2, VoxelType.Color8);
            }
        }

        Console.WriteLine(
            $"[Stage 2] DualGraph: corners={graph.Corners.Count}, squares={graph.Squares.Count}, " +
            $"activeQubes={graph.ActiveQubes.Count}, linkedHalfEdges={linkedEdges}");
        Assert(graph.ActiveQubes.Count > graph.Squares.Count, "Multi-height Qubes should be created.");

        // ------------------------------------------------------------------
        // STAGE 3: Two-Pass WFC Compilation & Solve
        // ------------------------------------------------------------------
        ModuleLibrary library = StarterModuleSet.BuildStarterLibrary();
        var solver = new TwoPassWfcSolver();
        bool solved = solver.Solve(library, graph.ActiveQubes, out string? contradiction);
        Assert(solved, $"Two-Pass WFC failed: {contradiction}");

        bool consistent = TwoPassWfcSolver.VerifyNeighborConsistency(library, graph.ActiveQubes, out string? mismatch);
        Assert(consistent, $"SideProfile verification failed: {mismatch}");

        var moduleCounts = new Dictionary<string, int>();
        int decorCount = 0;
        foreach (DualQube q in graph.ActiveQubes)
        {
            string name = library.Modules[q.CollapsedModule!.Value.ModuleIndex].Name;
            moduleCounts[name] = moduleCounts.GetValueOrDefault(name, 0) + 1;
            if (q.CollapsedDecor is { IsEmpty: false } dm && dm.ModuleIndex > 0)
                decorCount++;
        }

        int grassCount = moduleCounts.GetValueOrDefault("Courtyard_Grass");
        int cobbleCount = moduleCounts.GetValueOrDefault("Courtyard_Cobble");
        int archCount = moduleCounts.Where(k => k.Key.StartsWith("Overhang_Arch")).Sum(k => k.Value);
        int trussCount = moduleCounts.Where(k => k.Key.StartsWith("Floating_Truss")).Sum(k => k.Value);

        Console.WriteLine(
            $"[Stage 3] WFC Solved {graph.ActiveQubes.Count} Qubes cleanly (0 contradictions, " +
            $"{moduleCounts.Count} distinct structural types, {decorCount} Pass-2 decor items).");
        Console.WriteLine(
            $"          Grass={grassCount}, Cobble={cobbleCount}, Arches={archCount}, FloatingTrusses={trussCount}");

        Assert(grassCount > 0, "Enclosed courtyard should produce Grass.");
        Assert(cobbleCount > 0, "Open plaza touching seawall should produce Cobble.");
        Assert(archCount > 0, "Wall-adjacent H=2 overhang should produce Arches.");
        Assert(trussCount > 0, "Isolated floating island should produce FloatingTrusses.");

        // ------------------------------------------------------------------
        // STAGE 4: Bilinear Mesh Deformation + BigMeshMaster Free-List Reuse
        // ------------------------------------------------------------------
        var meshMaster = new BigMeshMaster();
        foreach (DualQube q in graph.ActiveQubes)
            ModuleBuilder.BuildQubeGeometry(q, library, meshMaster);
        int flushedInitial = meshMaster.FlushDirty();

        int totalVerts = 0, totalTris = 0;
        foreach (var bmList in meshMaster.Groups.Values)
        foreach (BigMesh bm in bmList)
        {
            totalVerts += bm.ActiveVertexCount;
            totalTris += bm.ActiveTriangleCount;
            ValidateMeshGeometry(bm);
        }

        DualCorner editCorner = wallRing[0];
        DualQube editedQube = editCorner.IncidentSquares[0].QubesByHeight[1];
        ModuleBuilder.DeconstructQube(editedQube, meshMaster);
        int freeVertsBeforeReuse = editedQube.MeshParts.Count == 0
            ? meshMaster.Groups["House"].Sum(b => b.AvailableVertIndexes.Count)
            : 0;
        Assert(freeVertsBeforeReuse > 0, "Deconstructing a House Qube must return vertices to BigMesh free-list.");

        ModuleBuilder.BuildQubeGeometry(editedQube, library, meshMaster);
        int freeVertsAfterReuse = meshMaster.Groups["House"].Sum(b => b.AvailableVertIndexes.Count);
        Assert(freeVertsAfterReuse < freeVertsBeforeReuse, "Rebuilding must recycle slots from BigMesh free-list.");
        meshMaster.FlushDirty();

        Console.WriteLine(
            $"[Stage 4] BigMeshMaster: materialGroups={meshMaster.Groups.Count}, activeVerts={totalVerts}, " +
            $"activeTris={totalTris}, flushedBuffers={flushedInitial}, slotReuse={freeVertsBeforeReuse}->{freeVertsAfterReuse}");

        // ------------------------------------------------------------------
        // STAGE 5: Spatial PropPlacer, Wires & OBJ Export
        // ------------------------------------------------------------------
        var propPlacer = new PropPlacer();
        propPlacer.RebuildForQubes(library, graph.ActiveQubes);
        int visibleProps = propPlacer.AllProps.Count(p => p.IsVisible);
        int hiddenProps = propPlacer.AllProps.Count - visibleProps;
        Assert(visibleProps > 0, "PropPlacer must place visible props.");
        Assert(hiddenProps > 0, "PropPlacer should suppress overlapping props by priority.");
        Assert(propPlacer.Wires.Count > 0, "PropPlacer should connect nearby anchor pairs with catenary wires.");

        string repoRoot = FindRepoRoot();
        string objPath = Path.Combine(repoRoot, "output", "sample_town.obj");
        ObjExporter.Export(meshMaster, objPath);
        Assert(File.Exists(objPath) && new FileInfo(objPath).Length > 1024, "Exported OBJ file must be non-empty.");

        Console.WriteLine(
            $"[Stage 5] PropPlacer: total={propPlacer.AllProps.Count}, visible={visibleProps}, " +
            $"overlapHidden={hiddenProps}, catenaryWires={propPlacer.Wires.Count}");
        Console.WriteLine($"          Exported OBJ: {objPath} ({new FileInfo(objPath).Length} bytes)");

        // ------------------------------------------------------------------
        // STAGE 6: Runtime Mod Loading & Hot-Reload Verification
        // ------------------------------------------------------------------
        var palette = new PaletteConfig();
        string modPath = Path.Combine(repoRoot, "mods", "example-mod.json");
        ModLoadSummary modSummary = ModEngine.LoadAndApplyManifest(modPath, library, palette);

        Assert(palette.VoxelColors[0] == "#D94B38" && palette.RoofColor == "#5E7B8C",
            "Mod palette overrides were not applied.");

        bool reloaded = ModEngine.HotReloadTown(graph, library, solver, meshMaster, propPlacer, out string? reloadErr);
        Assert(reloaded, $"Mod hot-reload failed: {reloadErr}");

        foreach (var bmList in meshMaster.Groups.Values)
        foreach (BigMesh bm in bmList)
            ValidateMeshGeometry(bm);

        int moddedWindmillDecors = graph.ActiveQubes.Count(q =>
            q.CollapsedDecor is { IsEmpty: false } d &&
            library.DecorModules[d.ModuleIndex].Name == "Mod_WindmillDecor");
        int moddedBlades = propPlacer.AllProps.Count(p => p.PropName == "Mod_WindmillBlades" && p.IsVisible);
        int moddedFlags = propPlacer.AllProps.Count(p => p.PropName == "Mod_RoofFlag" && p.IsVisible);

        Assert(moddedWindmillDecors > 0, "Custom modded decor (Mod_WindmillDecor) did not spawn during Pass 2 WFC.");
        Assert(moddedBlades > 0, "Attached mod prop (Mod_WindmillBlades) did not spawn.");
        Assert(moddedFlags > 0, "Injected mod prop (Mod_RoofFlag) did not spawn.");

        string moddedObjPath = Path.Combine(repoRoot, "output", "sample_town_modded.obj");
        ObjExporter.Export(meshMaster, moddedObjPath);
        Assert(File.Exists(moddedObjPath) && new FileInfo(moddedObjPath).Length > 1024, "Modded OBJ export failed.");

        Console.WriteLine(
            $"[Stage 6] ModEngine ({modSummary.ModId}): costOverrides={modSummary.CostOverridesApplied}, " +
            $"customDecors={modSummary.DecorsRegistered} (attachedTo={modSummary.ModulesAttachedTo}), " +
            $"injectedProps={modSummary.PropsInjected}");
        Console.WriteLine(
            $"          Hot-Reloaded: Mod_WindmillDecor={moddedWindmillDecors}, " +
            $"Mod_WindmillBlades={moddedBlades}, Mod_RoofFlag={moddedFlags}");
        Console.WriteLine($"          Exported Modded OBJ: {moddedObjPath} ({new FileInfo(moddedObjPath).Length} bytes)");
        Console.WriteLine("ALL VERIFICATION CHECKS PASSED.");
        return 0;
    }

    private static void ValidateMeshGeometry(BigMesh bm)
    {
        for (int i = 0; i < bm.Verts.Count; i++)
        {
            Vec3 p = bm.Verts[i];
            Vec3 n = bm.Normals[i];
            Assert(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z), "Non-finite vertex position.");
            Assert(float.IsFinite(n.X) && float.IsFinite(n.Y) && float.IsFinite(n.Z) && n.LengthSq > 0.5f, "Invalid vertex normal.");
        }

        for (int t = 0; t < bm.Tris.Count; t += 3)
        {
            int i0 = bm.Tris[t], i1 = bm.Tris[t + 1], i2 = bm.Tris[t + 2];
            if (i0 == 0 && i1 == 0 && i2 == 0) continue;
            Vec3 p0 = bm.Verts[i0], p1 = bm.Verts[i1], p2 = bm.Verts[i2];
            Vec3 faceNormal = Vec3.Cross(p1 - p0, p2 - p0);
            Assert(faceNormal.LengthSq > 1e-10f, "Active triangle collapsed to zero area.");
            Assert(Vec3.Dot(faceNormal, bm.Normals[i0]) > 0f,
                $"Winding mismatch on material={bm.MaterialName}: dot={Vec3.Dot(faceNormal, bm.Normals[i0])}");
        }
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                File.Exists(Path.Combine(dir.FullName, "README.md")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Assertion failed: " + message);
    }
}
