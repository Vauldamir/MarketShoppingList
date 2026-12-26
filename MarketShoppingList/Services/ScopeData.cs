using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace MarketShoppingList.Services;

/// <summary>A selectable market scope: Value is "region:X", "dc:X" or "world:X".</summary>
public sealed record ScopeOption(string Label, string Value, string ScopeName, ScopeKind Kind);

/// <summary>
/// Builds the scope list (regions, data centers, worlds) and world-id lookups
/// from the game's World / WorldDCGroupType sheets, matching the names
/// Universalis expects.
/// </summary>
public sealed class ScopeData
{
    public List<ScopeOption> Options { get; } = [];

    public Dictionary<uint, string> WorldNames { get; } = [];

    public Dictionary<uint, string> WorldDcNames { get; } = [];

    public ScopeData(IDataManager dataManager)
    {
        // Region ids used by WorldDCGroupType, with Universalis's spelling.
        var regionNames = new Dictionary<uint, string>
        {
            [1] = "Japan",
            [2] = "North-America",
            [3] = "Europe",
            [4] = "Oceania",
        };

        var dcs = new Dictionary<string, (uint Region, List<string> Worlds)>();

        var dcSheet = dataManager.GetExcelSheet<WorldDCGroupType>();

        foreach (var world in dataManager.GetExcelSheet<World>())
        {
            if (!world.IsPublic)
                continue;
            // World.DataCenter only identifies the region's first DC. The DC a
            // player sees is the next column, "LogicalDataCenter" in EXDSchema
            // but still unnamed in the Lumina.Excel that Dalamud ships.
            if (dcSheet.GetRowOrDefault(world.Unknown0) is not { } dc)
                continue;
            var dcName = dc.Name.ExtractText();
            var worldName = world.Name.ExtractText();
            var region = dc.Region.RowId;
            if (dcName.Length == 0 || worldName.Length == 0 || !regionNames.ContainsKey(region))
                continue;

            this.WorldNames[world.RowId] = worldName;
            this.WorldDcNames[world.RowId] = dcName;

            if (!dcs.TryGetValue(dcName, out var entry))
            {
                entry = (region, []);
                dcs[dcName] = entry;
            }

            entry.Worlds.Add(worldName);
        }

        foreach (var (region, label) in regionNames)
        {
            if (!dcs.Values.Any(d => d.Region == region))
                continue;
            this.Options.Add(new ScopeOption(
                $"Region: {label.Replace('-', ' ')}",
                $"region:{label}",
                label,
                ScopeKind.Region));
        }

        foreach (var (dcName, (region, worlds)) in dcs.OrderBy(kv => kv.Value.Region).ThenBy(kv => kv.Key, StringComparer.Ordinal))
        {
            this.Options.Add(new ScopeOption(
                $"DC: {dcName} ({regionNames[region].Replace('-', ' ')})",
                $"dc:{dcName}",
                dcName,
                ScopeKind.Dc));
            foreach (var worldName in worlds.OrderBy(w => w, StringComparer.Ordinal))
            {
                this.Options.Add(new ScopeOption(
                    $"    {worldName}",
                    $"world:{worldName}",
                    worldName,
                    ScopeKind.World));
            }
        }
    }

    public ScopeOption Find(string value) =>
        this.Options.FirstOrDefault(o => o.Value == value)
        ?? this.Options.FirstOrDefault(o => o.Kind == ScopeKind.Region)
        ?? this.Options[0];

    /// <summary>
    /// A world as shown to the user. Region-wide results span several logical
    /// DCs, so those also name the DC to travel to.
    /// </summary>
    public string DisplayWorld(uint? id, ScopeOption scope)
    {
        if (id is not { } worldId)
            return scope.Kind == ScopeKind.World ? scope.ScopeName : string.Empty;
        var world = this.WorldNames.GetValueOrDefault(worldId, $"World {worldId}");
        return scope.Kind == ScopeKind.Region && this.WorldDcNames.TryGetValue(worldId, out var dc)
            ? $"{world} ({dc})"
            : world;
    }
}
