using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MarketShoppingList.Services;
using Xunit;

namespace MarketShoppingList.Tests;

public class UniversalisClientTests
{
    [Fact]
    public async Task ReadsMultiItemResponses()
    {
        using var client = Client(url => Json(url.Contains("hq=true")
            ? """{"items":{"1":{"listings":[]},"2":{"listings":[{"pricePerUnit":9,"quantity":1,"worldID":64}]}}}"""
            : """{"items":{"1":{"listings":[{"pricePerUnit":5,"quantity":2,"worldID":63}]},"2":{"listings":[]}}}"""));

        var result = await client.FetchListingsAsync("Aether", [1, 2, 3]);

        Assert.Equal([new Listing(5, 2, 63)], result.Prices[1].Nq);
        Assert.Empty(result.Prices[1].Hq);
        Assert.Equal([new Listing(9, 1, 64)], result.Prices[2].Hq);
        Assert.Equal([3u], result.FailedItems);
    }

    [Fact]
    public async Task ReadsSingleItemResponses()
    {
        using var client = Client(_ => Json("""{"listings":[{"pricePerUnit":5,"quantity":2}]}"""));
        var result = await client.FetchListingsAsync("Gilgamesh", [1]);
        Assert.Equal([new Listing(5, 2, null)], result.Prices[1].Nq);
    }

    [Fact]
    public async Task SingleUnknownItemIsNotAnError()
    {
        using var client = Client(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var result = await client.FetchListingsAsync("Gilgamesh", [1]);
        Assert.Equal([1u], result.FailedItems);
        Assert.Empty(result.ErrorItems);
    }

    [Fact]
    public async Task TimeoutIsAFailureNotACancellation()
    {
        using var client = HangingClient(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAsync<TimeoutException>(() => client.FetchListingsAsync("Aether", [1]));
    }

    [Fact]
    public async Task CallerCancellationStaysACancellation()
    {
        using var client = HangingClient(Timeout.InfiniteTimeSpan);
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.FetchListingsAsync("Aether", [1], cts.Token));
    }

    [Fact]
    public async Task OneFailedChunkKeepsTheOthers()
    {
        using var client = Client(url => url.Contains("/101,102?")
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : Json("""{"items":{"1":{"listings":[]}}}"""));

        var result = await client.FetchListingsAsync("Aether", Enumerable.Range(1, 102).Select(i => (uint)i).ToList());

        Assert.Contains(1u, result.Prices.Keys);
        Assert.Equal([101u, 102u], result.ErrorItems);
        Assert.NotNull(result.LastError);
    }

    [Fact]
    public async Task ReadsItemDetailsWithoutAskingForBuyers()
    {
        var requested = string.Empty;
        using var client = Client(url =>
        {
            requested = url;
            return Json("""
                {"listings":[{"pricePerUnit":5,"quantity":2,"worldID":63,"hq":true,"retainerName":"Ronunu"}],
                 "recentHistory":[{"pricePerUnit":7,"quantity":1,"worldID":64,"hq":false,"timestamp":1798292852}],
                 "worldUploadTimes":{"63":1798265440827},"lastUploadTime":1798299451201,
                 "nqSaleVelocity":1.5,"hqSaleVelocity":0,"unitsForSale":2}
                """);
        });

        var details = await client.FetchDetailsAsync("Aether", 1);

        Assert.Equal([new MarketListing(5, 2, 63, true, "Ronunu")], details!.Listings);
        Assert.Equal([new MarketSale(7, 1, 64, false, 1798292852)], details.RecentHistory);
        Assert.Equal(1798265440827, details.UpdatedAt(63));
        Assert.Equal(1.5, details.NqSaleVelocity);
        Assert.DoesNotContain("buyer", requested);
    }

    [Fact]
    public async Task DetailsKeepOnlyTheLatestSales()
    {
        var sales = string.Join(",", Enumerable.Range(1, 150).Select(i => $$"""{"pricePerUnit":{{i}},"quantity":1}"""));
        using var client = Client(_ => Json($$"""{"recentHistory":[{{sales}}]}"""));

        var details = await client.FetchDetailsAsync("Aether", 1);

        Assert.Equal(100, details!.RecentHistory.Count);
        Assert.Equal(1, details.RecentHistory[0].PricePerUnit);
    }

    [Fact]
    public async Task DetailsOfAnUnknownItemAreNull()
    {
        using var client = Client(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        Assert.Null(await client.FetchDetailsAsync("Aether", 1));
    }

    [Fact]
    public async Task DetailsTimeoutIsAFailureNotACancellation()
    {
        using var client = HangingClient(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAsync<TimeoutException>(() => client.FetchDetailsAsync("Aether", 1));
    }

    [Theory]
    [InlineData(2, 2, 2)]
    [InlineData(6, 15, 6)]
    [InlineData(50, 318, 36)]
    public void CostWalksUpTheListings(int quantity, long gil, int filled)
    {
        Listing[] listings = [new(1, 2, 64), new(1, 3, 95), new(10, 30, 78), new(13, 1, 34)];
        var cost = PurchaseCost.Of(listings, quantity);
        Assert.Equal((gil, filled), (cost.Gil, cost.Filled));
    }

    [Fact]
    public void CostIsBrokenDownByWorld()
    {
        Listing[] listings = [new(1, 2, 64), new(3, 4, 95), new(5, 10, 64), new(9, 9, 34)];
        Assert.Equal(
            [new WorldShare(64, 6, 22), new WorldShare(95, 4, 12)],
            PurchaseCost.Of(listings, 10).Worlds);
    }

    private static HttpResponseMessage Json(string body) => new() { Content = new StringContent(body) };

    private static UniversalisClient Client(Func<string, HttpResponseMessage> respond) =>
        new(new HttpClient(new StubHandler((request, _) => Task.FromResult(respond(request.RequestUri!.ToString())))));

    private static UniversalisClient HangingClient(TimeSpan timeout) =>
        new(new HttpClient(new StubHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        })) { Timeout = timeout });

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            send(request, ct);
    }
}
