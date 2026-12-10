using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuadWfcTown;

/// <summary>
/// Runtime color configuration holding the 15 building voxel colors and 5 environment colors.
/// Supports mod overrides and palette texture regeneration hooks.
/// </summary>
public sealed class PaletteConfig
{
    public string[] VoxelColors { get; } =
    {
        "#EC4444", "#F38D5B", "#F3D666", "#D9E976", "#ACC37C",
        "#84D662", "#45CF70", "#49C8A5", "#49BACF", "#539AFF",
        "#7279CF", "#B95775", "#CFAA8C", "#B2A49D", "#DEDEDE"
    };

    public string BackgroundColor { get; set; } = "#659AA1";
    public string GrassColor { get; set; } = "#678070";
    public string RoofColor { get; set; } = "#DB8E60";
    public string PlateColor { get; set; } = "#9E4E4A";
    public string StoneColor { get; set; } = "#A6A6A6";

    public void ApplyOverrides(ModPaletteOverrides? overrides)
    {
        if (overrides is null) return;

        if (overrides.VoxelColorOverrides is not null)
        {
            foreach (var (key, hex) in overrides.VoxelColorOverrides)
            {
                if (int.TryParse(key, out int idx) && idx >= 0 && idx < VoxelColors.Length && !string.IsNullOrWhiteSpace(hex))
                    VoxelColors[idx] = hex;
            }
        }

        if (!string.IsNullOrWhiteSpace(overrides.BackgroundColor)) BackgroundColor = overrides.BackgroundColor;
        if (!string.IsNullOrWhiteSpace(overrides.GrassColor)) GrassColor = overrides.GrassColor;
        if (!string.IsNullOrWhiteSpace(overrides.RoofColor)) RoofColor = overrides.RoofColor;
        if (!string.IsNullOrWhiteSpace(overrides.PlateColor)) PlateColor = overrides.PlateColor;
        if (!string.IsNullOrWhiteSpace(overrides.StoneColor)) StoneColor = overrides.StoneColor;
    }
}

public sealed class ModManifest
{
    [JsonPropertyName("modId")] public string ModId { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("paletteOverrides")] public ModPaletteOverrides? PaletteOverrides { get; set; }
    [JsonPropertyName("costOverrides")] public List<ModCostOverride>? CostOverrides { get; set; }
    [JsonPropertyName("customDecors")] public List<ModCustomDecorEntry>? CustomDecors { get; set; }
    [JsonPropertyName("customProps")] public List<ModCustomPropEntry>? CustomProps { get; set; }
}

public sealed class ModPaletteOverrides
{
    [JsonPropertyName("voxelColorOverrides")] public Dictionary<string, string>? VoxelColorOverrides { get; set; }
    [JsonPropertyName("backgroundColor")] public string? BackgroundColor { get; set; }
    [JsonPropertyName("grassColor")] public string? GrassColor { get; set; }
    [JsonPropertyName("roofColor")] public string? RoofColor { get; set; }
    [JsonPropertyName("plateColor")] public string? PlateColor { get; set; }
    [JsonPropertyName("stoneColor")] public string? StoneColor { get; set; }
}

public sealed class ModCostOverride
{
    [JsonPropertyName("modulePrefix")] public string ModulePrefix { get; set; } = "";
    [JsonPropertyName("costDelta")] public int CostDelta { get; set; }
}

public sealed class ModCustomDecorEntry
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("cost")] public int Cost { get; set; }
    [JsonPropertyName("overlapTag")] public string OverlapTag { get; set; } = "RoofFeature";
    [JsonPropertyName("targetModulePrefix")] public string TargetModulePrefix { get; set; } = "";
    [JsonPropertyName("requireRoof")] public bool RequireRoof { get; set; }
    [JsonPropertyName("materialName")] public string MaterialName { get; set; } = "Prop";
    [JsonPropertyName("boxMin")] public float[]? BoxMin { get; set; }
    [JsonPropertyName("boxMax")] public float[]? BoxMax { get; set; }
    [JsonPropertyName("attachedProp")] public ModAttachedProp? AttachedProp { get; set; }
}

public sealed class ModAttachedProp
{
    [JsonPropertyName("propName")] public string PropName { get; set; } = "";
    [JsonPropertyName("localPos01")] public float[]? LocalPos01 { get; set; }
    [JsonPropertyName("rotationByte")] public byte RotationByte { get; set; }
    [JsonPropertyName("cornerIndex")] public byte CornerIndex { get; set; }
    [JsonPropertyName("priorityAdd")] public int PriorityAdd { get; set; }
    [JsonPropertyName("isWireAnchor")] public bool IsWireAnchor { get; set; }
}

public sealed class ModCustomPropEntry
{
    [JsonPropertyName("targetModulePrefix")] public string TargetModulePrefix { get; set; } = "";
    [JsonPropertyName("requireRoof")] public bool RequireRoof { get; set; }
    [JsonPropertyName("propName")] public string PropName { get; set; } = "";
    [JsonPropertyName("localPos01")] public float[]? LocalPos01 { get; set; }
    [JsonPropertyName("rotationByte")] public byte RotationByte { get; set; }
    [JsonPropertyName("cornerIndex")] public byte CornerIndex { get; set; }
    [JsonPropertyName("priorityAdd")] public int PriorityAdd { get; set; }
    [JsonPropertyName("isWireAnchor")] public bool IsWireAnchor { get; set; }
}

public readonly record struct ModLoadSummary(
    string ModId,
    int CostOverridesApplied,
    int DecorsRegistered,
    int ModulesAttachedTo,
    int PropsInjected);

/// <summary>
/// Runtime modding engine supporting JSON manifest loading, WFC cost overrides,
/// custom Pass-2 decor injection with DecorOverlaps wiring, prop injection, and safe town hot-reload.
/// </summary>
public static class ModEngine
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    public static ModLoadSummary LoadAndApplyManifest(
        string jsonPath,
        ModuleLibrary library,
        PaletteConfig palette)
    {
        string json = File.ReadAllText(jsonPath);
        ModManifest manifest = JsonSerializer.Deserialize<ModManifest>(json, JsonOpts)
            ?? throw new InvalidDataException($"Failed to parse mod manifest: {jsonPath}");

        palette.ApplyOverrides(manifest.PaletteOverrides);

        int costHits = 0;
        if (manifest.CostOverrides is not null)
        {
            foreach (ModCostOverride ov in manifest.CostOverrides)
                costHits += OverrideModuleCost(library, ov.ModulePrefix, ov.CostDelta);
        }

        int decorsAdded = 0;
        int decorAttachments = 0;
        if (manifest.CustomDecors is not null)
        {
            foreach (ModCustomDecorEntry entry in manifest.CustomDecors)
            {
                var mesh = new ModuleMesh(entry.MaterialName, MaterialType.None, 0);
                if (entry.BoxMin is { Length: 3 } bMin && entry.BoxMax is { Length: 3 } bMax)
                    mesh.AddBox(bMin[0], bMin[1], bMin[2], bMax[0], bMax[1], bMax[2]);

                PropPlacement? attached = entry.AttachedProp is { } ap
                    ? ToPropPlacement(ap.PropName, ap.LocalPos01, ap.RotationByte, ap.CornerIndex, ap.PriorityAdd, ap.IsWireAnchor)
                    : null;

                decorAttachments += RegisterCustomDecor(
                    library,
                    entry.Name,
                    entry.Cost,
                    entry.OverlapTag,
                    mesh,
                    entry.TargetModulePrefix,
                    entry.RequireRoof,
                    attached);
                decorsAdded++;
            }
        }

        int propsInjected = 0;
        if (manifest.CustomProps is not null)
        {
            foreach (ModCustomPropEntry entry in manifest.CustomProps)
            {
                PropPlacement pp = ToPropPlacement(
                    entry.PropName,
                    entry.LocalPos01,
                    entry.RotationByte,
                    entry.CornerIndex,
                    entry.PriorityAdd,
                    entry.IsWireAnchor);
                propsInjected += InjectPropOntoModules(library, entry.TargetModulePrefix, entry.RequireRoof, pp);
            }
        }

        return new ModLoadSummary(manifest.ModId, costHits, decorsAdded, decorAttachments, propsInjected);
    }

    public static int OverrideModuleCost(ModuleLibrary library, string modulePrefix, int costDelta)
    {
        int count = 0;
        foreach (WfcModule mod in library.Modules)
        {
            if (mod.Name.StartsWith(modulePrefix, StringComparison.Ordinal))
            {
                mod.Cost += costDelta;
                count++;
            }
        }
        return count;
    }

    public static int RegisterCustomDecor(
        ModuleLibrary library,
        string decorName,
        int cost,
        string overlapTag,
        ModuleMesh mesh,
        string targetModulePrefix,
        bool requireRoof = false,
        PropPlacement? attachedProp = null)
    {
        int idx = library.DecorModules.Count;
        var dm = new WfcDecorModule(idx, decorName, cost, overlapTag);
        if (mesh.Tris.Count > 0)
            dm.Meshes.Add((mesh, 0));
        if (attachedProp.HasValue)
            dm.PropPlacements.Add(attachedProp.Value);
        library.DecorModules.Add(dm);

        // Wire DecorOverlaps against all existing decors sharing the same OverlapTag (and self)
        foreach (WfcDecorModule existing in library.DecorModules)
        {
            if (!string.Equals(existing.OverlapTag, overlapTag, StringComparison.Ordinal))
                continue;
            var pair = existing.Index <= idx ? (existing.Index, idx) : (idx, existing.Index);
            library.DecorOverlaps.Add(pair);
        }

        int attachedCount = 0;
        foreach (WfcModule mod in library.Modules)
        {
            if (!MatchesTarget(mod, targetModulePrefix, requireRoof))
                continue;
            mod.DecorModules.Add(new OrientedModule(idx, 0, true));
            attachedCount++;
        }
        return attachedCount;
    }

    public static int InjectPropOntoModules(
        ModuleLibrary library,
        string targetModulePrefix,
        bool requireRoof,
        PropPlacement prop)
    {
        int injected = 0;
        foreach (WfcModule mod in library.Modules)
        {
            if (!MatchesTarget(mod, targetModulePrefix, requireRoof))
                continue;
            mod.PropPlacements.Add(prop);
            injected++;
        }
        return injected;
    }

    /// <summary>
    /// Safely hot-reloads an active town after modding ModuleLibrary or PaletteConfig:
    /// Deconstruct Qubes -> Re-solve WFC -> Rebuild Deformed Meshes -> Rebuild Props -> FlushDirty.
    /// </summary>
    public static bool HotReloadTown(
        DualGraph graph,
        ModuleLibrary library,
        TwoPassWfcSolver solver,
        BigMeshMaster meshMaster,
        PropPlacer propPlacer,
        out string? error)
    {
        foreach (DualQube q in graph.ActiveQubes)
            ModuleBuilder.DeconstructQube(q, meshMaster);

        if (!solver.Solve(library, graph.ActiveQubes, out error))
            return false;

        if (!TwoPassWfcSolver.VerifyNeighborConsistency(library, graph.ActiveQubes, out error))
            return false;

        foreach (DualQube q in graph.ActiveQubes)
            ModuleBuilder.BuildQubeGeometry(q, library, meshMaster);

        meshMaster.FlushDirty();
        propPlacer.RebuildForQubes(library, graph.ActiveQubes);
        return true;
    }

    private static bool MatchesTarget(WfcModule mod, string prefix, bool requireRoof)
    {
        if (!mod.Name.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        if (requireRoof && !mod.Meshes.Any(m => m.Mesh.MaterialName == "Roof"))
            return false;
        return true;
    }

    private static PropPlacement ToPropPlacement(
        string propName,
        float[]? pos,
        byte rotByte,
        byte cornerIdx,
        int prioAdd,
        bool isWireAnchor)
    {
        Vec3 localPos = pos is { Length: 3 }
            ? new Vec3(pos[0], pos[1], pos[2])
            : new Vec3(0.5f, 1.0f, 0.5f);
        return new PropPlacement(propName, localPos, Vec3.One, rotByte, cornerIdx, prioAdd, isWireAnchor);
    }
}
