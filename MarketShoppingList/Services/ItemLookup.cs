using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace MarketShoppingList.Services;

public sealed record ItemCandidate(uint Id, string Name);

public enum ResolveStatus
{
    Resolved,
    Ambiguous,
    Unmarketable,
    NotFound,
}

public sealed record ResolveResult(
    ResolveStatus Status,
    string Input,
    ItemCandidate? Item,
    List<ItemCandidate> Candidates,
    string? UnmarketableName);

/// <summary>
/// Resolves item names against the game's own Item sheet (via Lumina), the
/// in-game replacement for the web app's XIVAPI lookup: exact, local, and
/// aware of marketability (ItemSearchCategory 0 means untradable).
/// </summary>
public sealed class ItemLookup
{
    private const int MaxCandidates = 50;

    private readonly List<(uint Id, string Name, bool Marketable)> items;

    public ItemLookup(List<(uint Id, string Name, bool Marketable)> items) => this.items = items;

    public static ItemLookup FromGameData(IDataManager dataManager)
    {
        var items = new List<(uint Id, string Name, bool Marketable)>();
        foreach (var row in dataManager.GetExcelSheet<Item>())
        {
            var name = row.Name.ExtractText().Trim(); // a few sheet names have trailing spaces
            if (name.Length == 0)
                continue;
            items.Add((row.RowId, name, row.ItemSearchCategory.RowId > 0));
        }

        return new ItemLookup(items);
    }

    /// <summary>
    /// An exact case-insensitive match wins; an exactly named but untradable
    /// item reports Unmarketable instead of silently resolving to a similarly
    /// named tradable one. Otherwise a single substring match is accepted,
    /// several are ambiguous and left for the user to choose from, none is not
    /// found.
    /// </summary>
    public ResolveResult Resolve(string input)
    {
        var query = Normalize(input);
        if (query.Length == 0)
            return new ResolveResult(ResolveStatus.NotFound, input, null, [], null);

        ItemCandidate? exactMarketable = null;
        string? exactUnmarketable = null;
        var candidates = new List<ItemCandidate>();

        foreach (var (id, name, marketable) in this.items)
        {
            if (string.Equals(name, query, StringComparison.OrdinalIgnoreCase))
            {
                if (marketable)
                    exactMarketable ??= new ItemCandidate(id, name);
                else
                    exactUnmarketable ??= name;
                continue;
            }

            if (marketable && name.Contains(query, StringComparison.OrdinalIgnoreCase))
                candidates.Add(new ItemCandidate(id, name));
        }

        if (exactMarketable is not null)
            return new ResolveResult(ResolveStatus.Resolved, input, exactMarketable, [exactMarketable], null);
        if (exactUnmarketable is not null)
            return new ResolveResult(ResolveStatus.Unmarketable, input, null, [], exactUnmarketable);
        if (candidates.Count == 0)
            return new ResolveResult(ResolveStatus.NotFound, input, null, [], null);
        if (candidates.Count == 1)
            return new ResolveResult(ResolveStatus.Resolved, input, candidates[0], candidates, null);

        // Shortest names first: the plainest match tops the dropdown.
        candidates.Sort((a, b) => a.Name.Length != b.Name.Length
            ? a.Name.Length.CompareTo(b.Name.Length)
            : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        if (candidates.Count > MaxCandidates)
            candidates.RemoveRange(MaxCandidates, candidates.Count - MaxCandidates);
        return new ResolveResult(ResolveStatus.Ambiguous, input, null, candidates, null);
    }

    private static string Normalize(string input) =>
        input.Replace('\u2018', '\'').Replace('\u2019', '\'').Trim();
}
