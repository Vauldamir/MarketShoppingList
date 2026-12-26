using System;
using System.Threading;
using System.Threading.Tasks;
using MarketShoppingList.Services;
using Xunit;

namespace MarketShoppingList.Tests;

public class LatestTaskTests
{
    [Fact]
    public void HandsOverAResultOnce()
    {
        using var task = new LatestTask<int>();
        task.Start(_ => Task.FromResult(5));

        Assert.Equal((5, null), Take(task));
        Assert.False(task.IsPending);
        Assert.False(task.TryTake(out _, out _));
    }

    [Fact]
    public void ReportsFailures()
    {
        using var task = new LatestTask<int>();
        task.Start(_ => throw new InvalidOperationException("broken"));
        Assert.Equal("broken", Take(task).Error?.Message);
    }

    [Fact]
    public void ANewStartCancelsAndReplacesTheOldOne()
    {
        using var task = new LatestTask<int>();
        using var cancelled = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        task.Start(async ct =>
        {
            ct.Register(cancelled.Set);
            started.Set();
            await Task.Delay(Timeout.Infinite, ct);
            return 1;
        });
        Assert.True(started.Wait(TimeSpan.FromSeconds(5)));

        task.Start(_ => Task.FromResult(2));

        Assert.True(cancelled.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal((2, null), Take(task));
    }

    private static (int Result, Exception? Error) Take(LatestTask<int> task)
    {
        int result = 0;
        Exception? error = null;
        Assert.True(SpinWait.SpinUntil(() => task.TryTake(out result, out error), TimeSpan.FromSeconds(5)));
        return (result, error);
    }
}
