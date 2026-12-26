using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MarketShoppingList.Services;

public enum ScopeKind
{
    World,
    Dc,
    Region,
}

/// <summary>WorldId is null for single-world queries, where it is implied.</summary>
public sealed record Listing(long PricePerUnit, int Quantity, uint? WorldId);

/// <summary>Current listings per quality, cheapest first.</summary>
public sealed record ItemPrices(uint ItemId, IReadOnlyList<Listing> Nq, IReadOnlyList<Listing> Hq);

/// <summary>The part of a purchase made on one world.</summary>
public sealed record WorldShare(uint? WorldId, int Quantity, long Gil);

/// <summary>
/// Gil for the cheapest Filled units, which may be fewer than asked for, and
/// the worlds they are on, cheapest listing first.
/// </summary>
public sealed record PurchaseCost(long Gil, int Filled, IReadOnlyList<WorldShare> Worlds)
{
    /// <summary>
    /// Fills the quantity from the cheapest listings up. Counts only the units
    /// needed, although the game sells each listing as a whole stack.
    /// </summary>
    public static PurchaseCost Of(IReadOnlyList<Listing> listings, int quantity)
    {
        long gil = 0;
        var filled = 0;
        var worlds = new List<WorldShare>();
        foreach (var listing in listings)
        {
            var take = Math.Min(listing.Quantity, quantity - filled);
            var takeGil = listing.PricePerUnit * take;
            gil += takeGil;
            filled += take;

            var index = worlds.FindIndex(w => w.WorldId == listing.WorldId);
            if (index < 0)
                worlds.Add(new WorldShare(listing.WorldId, take, takeGil));
            else
                worlds[index] = new WorldShare(listing.WorldId, worlds[index].Quantity + take, worlds[index].Gil + takeGil);

            if (filled == quantity)
                break;
        }

        return new PurchaseCost(gil, filled, worlds);
    }
}

public sealed class PriceFetchResult
{
    public Dictionary<uint, ItemPrices> Prices { get; } = [];

    /// <summary>Ids Universalis does not know.</summary>
    public List<uint> FailedItems { get; } = [];

    /// <summary>Ids whose request failed (network or server error); retryable.</summary>
    public List<uint> ErrorItems { get; } = [];

    /// <summary>The most recent failure behind ErrorItems.</summary>
    public Exception? LastError { get; set; }
}

/// <summary>
/// Client for the Universalis current-listings endpoint: per 100 ids, one
/// request for NQ and one for HQ so neither crowds the other out of the
/// listing cap. Failed chunks are kept partial rather than fatal.
/// </summary>
public sealed class UniversalisClient : IDisposable
{
    /// <summary>Listings fetched per item and quality; there may be more on the board.</summary>
    public const int MaxListings = 100;

    private const string BaseUrl = "https://universalis.app/api/v2";
    private const int MaxIdsPerRequest = 100;

    // Multi-item responses nest listings under "items"; single-item ones do not.
    private const string Fields =
        "items.listings.pricePerUnit,items.listings.quantity,items.listings.worldID,"
        + "listings.pricePerUnit,listings.quantity,listings.worldID";

    private const int MaxSales = 100;

    // Universalis works out sales per day from the sales it returns, so asking
    // for only those shown would understate items that sell quickly.
    private const int RequestedSales = 1000;

    // Buyer names are other players' characters, so they are never requested.
    private const string DetailFields =
        "listings.pricePerUnit,listings.quantity,listings.worldID,listings.hq,listings.retainerName,"
        + "recentHistory.pricePerUnit,recentHistory.quantity,recentHistory.worldID,recentHistory.hq,recentHistory.timestamp,"
        + "worldUploadTimes,lastUploadTime,nqSaleVelocity,hqSaleVelocity,unitsForSale";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient http;

    public UniversalisClient()
        : this(new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
    {
    }

    public UniversalisClient(HttpClient http) => this.http = http;

    public void Dispose() => this.http.Dispose();

    /// <summary>
    /// Fetch the cheapest current NQ/HQ listings per item within the given scope.
    /// <paramref name="scopeName"/> is a world, data center, or region name as
    /// Universalis spells it (e.g. "Gilgamesh", "Aether", "North-America").
    /// Throws only when every chunk failed, or when <paramref name="ct"/> is
    /// cancelled; a timeout is a failure, not a cancellation.
    /// </summary>
    public async Task<PriceFetchResult> FetchListingsAsync(
        string scopeName,
        IReadOnlyList<uint> itemIds,
        CancellationToken ct = default)
    {
        var result = new PriceFetchResult();

        foreach (var chunk in itemIds.Chunk(MaxIdsPerRequest))
        {
            try
            {
                var responses = await Task.WhenAll(
                    this.FetchChunkAsync(scopeName, chunk, false, ct),
                    this.FetchChunkAsync(scopeName, chunk, true, ct));
                foreach (var id in chunk)
                {
                    var nq = responses[0].GetValueOrDefault(id);
                    var hq = responses[1].GetValueOrDefault(id);
                    if (nq is null && hq is null)
                        result.FailedItems.Add(id);
                    else
                        result.Prices[id] = new ItemPrices(id, nq ?? [], hq ?? []);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                result.ErrorItems.AddRange(chunk);
                result.LastError = e is OperationCanceledException timeout ? TimedOut(timeout) : e;
            }
        }

        if (result.ErrorItems.Count == itemIds.Count && result.LastError is not null)
            throw result.LastError;
        return result;
    }

    /// <summary>
    /// Fetch every current listing and the latest sales of one item. Null when
    /// Universalis does not know the item. Throws like
    /// <see cref="FetchListingsAsync"/>.
    /// </summary>
    public async Task<ItemDetails?> FetchDetailsAsync(string scopeName, uint itemId, CancellationToken ct = default)
    {
        var url = $"{BaseUrl}/{Uri.EscapeDataString(scopeName)}/{itemId}?entries={RequestedSales}&fields={DetailFields}";
        try
        {
            using var response = await this.http.GetAsync(url, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;
            response.EnsureSuccessStatusCode();
            var details = await response.Content.ReadFromJsonAsync<ItemDetails>(JsonOptions, ct)
                          ?? throw new InvalidOperationException("Empty response from Universalis.");
            if (details.RecentHistory.Count > MaxSales)
                details.RecentHistory.RemoveRange(MaxSales, details.RecentHistory.Count - MaxSales);
            return details;
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw TimedOut(e);
        }
    }

    // HttpClient reports its timeout as a cancellation.
    private static TimeoutException TimedOut(OperationCanceledException e) =>
        new("Universalis did not respond in time.", e);

    /// <summary>Listings by item id; ids Universalis does not know are absent.</summary>
    private async Task<Dictionary<uint, List<Listing>>> FetchChunkAsync(
        string scopeName,
        uint[] ids,
        bool hq,
        CancellationToken ct)
    {
        var url = $"{BaseUrl}/{Uri.EscapeDataString(scopeName)}/{string.Join(",", ids)}"
                  + $"?listings={MaxListings}&entries=0&hq={(hq ? "true" : "false")}&fields={Fields}";
        using var response = await this.http.GetAsync(url, ct);

        // Only a single-item query answers an unknown id with 404.
        if (ids.Length == 1 && response.StatusCode == HttpStatusCode.NotFound)
            return [];
        response.EnsureSuccessStatusCode();

        var data = await response.Content.ReadFromJsonAsync<ListingsResponse>(JsonOptions, ct)
                   ?? throw new InvalidOperationException("Empty response from Universalis.");
        if (ids.Length == 1)
            return new Dictionary<uint, List<Listing>> { [ids[0]] = data.Listings ?? [] };
        return (data.Items ?? []).ToDictionary(kv => kv.Key, kv => kv.Value.Listings ?? []);
    }

    private sealed class ListingsResponse
    {
        public Dictionary<uint, ItemListings>? Items { get; set; }

        public List<Listing>? Listings { get; set; }
    }

    private sealed class ItemListings
    {
        public List<Listing>? Listings { get; set; }
    }
}
