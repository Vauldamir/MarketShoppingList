using System.Collections.Generic;
using MarketShoppingList.Windows;
using Xunit;

namespace MarketShoppingList.Tests;

public class RowSortTests
{
    private static readonly long?[] Prices = [20, null, 5, 10];

    [Fact]
    public void MissingValuesComeLastAscending() =>
        Assert.Equal(new List<long?> { 5, 10, 20, null }, RowSort.By(Prices, p => p, descending: false));

    [Fact]
    public void MissingValuesComeLastDescending() =>
        Assert.Equal(new List<long?> { 20, 10, 5, null }, RowSort.By(Prices, p => p, descending: true));
}
