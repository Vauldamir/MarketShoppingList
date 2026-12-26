using System;
using System.Collections.Generic;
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

public sealed record LowestPrice(long Price, uint? WorldId);

public sealed record ItemPrices(uint ItemId, LowestPrice? Nq, LowestPrice? Hq);

public sealed class PriceFetchResult
{
    public Dictionary<uint, ItemPrices> Prices { get; } = [];

    /// <summary>Ids Universalis itself rejected.</summary>
    public List<uint> FailedItems { get; } = [];

    /// <summary>Ids whose request failed (network or server error); retryable.</summary>
    public List<uint> ErrorItems { get; } = [];
}

/// <summary>
/// Client for the Universalis aggregated market endpoint. Same model as the
/// companion web app: one request per 100 ids, lowest NQ/HQ listing per item
/// for the requested scope, failed chunks kept partial rather than fatal.
/// </summary>
public sealed class UniversalisClient : IDisposable
{
    private const string BaseUrl = "https://universalis.app/api/v2";
    private const int MaxIdsPerRequest = 100;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient http = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    public void Dispose() => this.http.Dispose();

    /// <summary>
    /// Fetch the lowest current NQ/HQ listing per item within the given scope.
    /// <paramref name="scopeName"/> is a world, data center, or region name as
    /// Universalis spells it (e.g. "Gilgamesh", "Aether", "North-America").
    /// Throws only when every chunk failed.
    /// </summary>
    public async Task<PriceFetchResult> FetchLowestPricesAsync(
        string scopeName,
        ScopeKind scope,
        IReadOnlyList<uint> itemIds,
        CancellationToken ct = default)
    {
        var result = new PriceFetchResult();
        Exception? lastError = null;

        for (var i = 0; i < itemIds.Count; i += MaxIdsPerRequest)
        {
            var count = Math.Min(MaxIdsPerRequest, itemIds.Count - i);
            var chunk = new List<uint>(count);
            for (var j = 0; j < count; j++)
                chunk.Add(itemIds[i + j]);

            var url = $"{BaseUrl}/aggregated/{Uri.EscapeDataString(scopeName)}/{string.Join(",", chunk)}";
            AggregatedResponse? data;
            try
            {
                data = await this.http.GetFromJsonAsync<AggregatedResponse>(url, JsonOptions, ct)
                       ?? throw new InvalidOperationException("Empty response from Universalis.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                result.ErrorItems.AddRange(chunk);
                lastError = e;
                continue;
            }

            foreach (var row in data.Results ?? [])
            {
                result.Prices[row.ItemId] = new ItemPrices(
                    row.ItemId,
                    PickScope(row.Nq?.MinListing, scope),
                    PickScope(row.Hq?.MinListing, scope));
            }

            if (data.FailedItems is { } failed)
                result.FailedItems.AddRange(failed);
        }

        if (result.ErrorItems.Count == itemIds.Count && lastError is not null)
            throw lastError;
        return result;
    }

    private static LowestPrice? PickScope(MinListing? listing, ScopeKind scope)
    {
        var point = scope switch
        {
            ScopeKind.World => listing?.World,
            ScopeKind.Dc => listing?.Dc,
            ScopeKind.Region => listing?.Region,
            _ => null,
        };
        return point is null ? null : new LowestPrice(point.Price, point.WorldId);
    }

    private sealed class AggregatedResponse
    {
        public List<AggregatedResult>? Results { get; set; }

        public List<uint>? FailedItems { get; set; }
    }

    private sealed class AggregatedResult
    {
        public uint ItemId { get; set; }

        public QualityBlock? Nq { get; set; }

        public QualityBlock? Hq { get; set; }
    }

    private sealed class QualityBlock
    {
        public MinListing? MinListing { get; set; }
    }

    private sealed class MinListing
    {
        public PricePoint? World { get; set; }

        public PricePoint? Dc { get; set; }

        public PricePoint? Region { get; set; }
    }

    private sealed class PricePoint
    {
        public long Price { get; set; }

        public uint? WorldId { get; set; }
    }
}
