using System;
using System.Collections.Generic;
using System.Linq;

namespace MarketShoppingList.Services;

/// <summary>WorldId is null for single-world queries, where it is implied.</summary>
public sealed record MarketListing(long PricePerUnit, int Quantity, uint? WorldId, bool Hq, string? RetainerName)
{
    public long Total => this.PricePerUnit * this.Quantity;
}

/// <summary>A completed sale; Timestamp is in Unix seconds.</summary>
public sealed record MarketSale(long PricePerUnit, int Quantity, uint? WorldId, bool Hq, long Timestamp);

/// <summary>What one world has for sale; UpdatedAt is in Unix milliseconds.</summary>
public sealed record WorldSummary(uint? WorldId, long? CheapestNq, long? CheapestHq, long Units, long UpdatedAt);

/// <summary>Everything shown for a single item within one scope.</summary>
public sealed class ItemDetails
{
    /// <summary>All current listings, cheapest first.</summary>
    public List<MarketListing> Listings { get; init; } = [];

    /// <summary>The latest sales, newest first.</summary>
    public List<MarketSale> RecentHistory { get; init; } = [];

    /// <summary>Unix milliseconds by world id; empty for single-world queries.</summary>
    public Dictionary<uint, long> WorldUploadTimes { get; init; } = [];

    public long LastUploadTime { get; init; }

    public double NqSaleVelocity { get; init; }

    public double HqSaleVelocity { get; init; }

    public long UnitsForSale { get; init; }

    /// <summary>
    /// Median price of recent sales. Averages are useless here: a single
    /// joke listing or sale at 999,999,999 gil drags them into the millions.
    /// </summary>
    public long? TypicalPrice(bool hq)
    {
        var prices = this.RecentHistory.Where(s => s.Hq == hq).Select(s => s.PricePerUnit).Order().ToList();
        if (prices.Count == 0)
            return null;
        var middle = prices.Count / 2;
        return prices.Count % 2 == 1 ? prices[middle] : (prices[middle - 1] + prices[middle]) / 2;
    }

    /// <summary>When the data for a world was last uploaded, in Unix milliseconds.</summary>
    public long UpdatedAt(uint? worldId) =>
        worldId is { } id ? this.WorldUploadTimes.GetValueOrDefault(id) : this.LastUploadTime;

    /// <summary>One entry per world with data, including those with nothing for sale.</summary>
    public List<WorldSummary> SummarizeWorlds()
    {
        var byWorld = this.Listings.ToLookup(l => l.WorldId);
        var worlds = this.WorldUploadTimes.Keys.Select(id => (uint?)id).Union(byWorld.Select(g => g.Key));
        return worlds.Select(id => new WorldSummary(
            id,
            byWorld[id].Where(l => !l.Hq).Min(l => (long?)l.PricePerUnit),
            byWorld[id].Where(l => l.Hq).Min(l => (long?)l.PricePerUnit),
            byWorld[id].Sum(l => (long)l.Quantity),
            this.UpdatedAt(id))).ToList();
    }
}
