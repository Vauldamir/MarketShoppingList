using System;
using MarketShoppingList.Services;
using Xunit;

namespace MarketShoppingList.Tests;

public class RelativeTimeTests
{
    [Theory]
    [InlineData(-30, "just now")] // clocks disagree
    [InlineData(59, "just now")]
    [InlineData(60, "1m ago")]
    [InlineData(7199, "1h ago")]
    [InlineData(172800, "2d ago")]
    public void FormatsTheAge(int secondsAgo, string expected)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_798_300_000);
        Assert.Equal(expected, RelativeTime.Format(now.AddSeconds(-secondsAgo).ToUnixTimeMilliseconds(), now));
    }

    [Fact]
    public void AMissingTimeIsUnknown() => Assert.Equal("unknown", RelativeTime.Format(0, DateTimeOffset.UtcNow));
}
