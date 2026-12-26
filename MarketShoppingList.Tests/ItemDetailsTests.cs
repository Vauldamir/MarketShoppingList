using System.Collections.Generic;
using System.Linq;
using MarketShoppingList.Services;
using Xunit;

namespace MarketShoppingList.Tests;

public class ItemDetailsTests
{
    [Theory]
    [InlineData(new long[] { }, null)]
    [InlineData(new long[] { 7 }, 7L)]
    [InlineData(new long[] { 10, 20 }, 15L)]
    [InlineData(new long[] { 999_999_999, 100, 90 }, 100L)]
    public void TypicalPriceIsTheMedianSale(long[] prices, long? expected)
    {
        var details = new ItemDetails
        {
            RecentHistory = prices.Select(p => new MarketSale(p, 1, 63, false, 0))
                .Append(new MarketSale(5000, 1, 63, true, 0)).ToList(),
        };
        Assert.Equal(expected, details.TypicalPrice(hq: false));
        Assert.Equal(5000, details.TypicalPrice(hq: true));
    }

    [Fact]
    public void SummarizesEveryWorldWithData()
    {
        var details = new ItemDetails
        {
            Listings = [new(5, 2, 63, false, null), new(9, 1, 63, true, null), new(6, 3, 63, false, null)],
            WorldUploadTimes = new Dictionary<uint, long> { [63] = 100, [64] = 200 },
        };
        Assert.Equal(
            [new WorldSummary(63, 5, 9, 6, 100), new WorldSummary(64, null, null, 0, 200)],
            details.SummarizeWorlds());
    }

    [Fact]
    public void SingleWorldQueriesUseTheOverallUploadTime()
    {
        var details = new ItemDetails { Listings = [new(5, 2, null, false, null)], LastUploadTime = 300 };
        Assert.Equal([new WorldSummary(null, 5, null, 2, 300)], details.SummarizeWorlds());
    }
}
