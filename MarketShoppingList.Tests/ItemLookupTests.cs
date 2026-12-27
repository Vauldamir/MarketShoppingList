using System.Linq;
using MarketShoppingList.Services;
using Xunit;

namespace MarketShoppingList.Tests;

public class ItemLookupTests
{
    [Fact]
    public void ExactMatchBeatsPartialMatches()
    {
        var result = new ItemLookup([(1, "Hi-Potion", true), (2, "Potion", true)]).Resolve("potion");
        Assert.Equal(ResolveStatus.Resolved, result.Status);
        Assert.Equal(2u, result.Item!.Id);
    }

    [Fact]
    public void ExactUntradableIsReportedRatherThanReplaced()
    {
        var result = new ItemLookup([(1, "Potion", false), (2, "Hi-Potion", true)]).Resolve("Potion");
        Assert.Equal(ResolveStatus.Unmarketable, result.Status);
        Assert.Null(result.Item);
    }

    [Fact]
    public void ShortestMatchIsFoundBeyondTheCandidateCap()
    {
        var items = Enumerable.Range(1, 200).Select(i => ((uint)i, $"Long Hammer Name {i}", true)).ToList();
        items.Add((999, "Hammers", true));

        var result = new ItemLookup(items).Resolve("Hammer");

        Assert.Equal(ResolveStatus.Ambiguous, result.Status);
        Assert.Equal(999u, result.Candidates[0].Id);
        Assert.Equal(50, result.Candidates.Count);
    }

    [Fact]
    public void SeveralMatchesAreLeftForTheUserToChoose()
    {
        var result = new ItemLookup([(1, "Cobalt Ore", true), (2, "Cobalt Awl", true)]).Resolve("Cobalt");
        Assert.Equal(ResolveStatus.Ambiguous, result.Status);
        Assert.Null(result.Item);
        Assert.Equal(2, result.Candidates.Count);
    }

    [Fact]
    public void UnknownNameIsNotFound() =>
        Assert.Equal(ResolveStatus.NotFound, new ItemLookup([(1, "Potion", true)]).Resolve("Ether").Status);
}
