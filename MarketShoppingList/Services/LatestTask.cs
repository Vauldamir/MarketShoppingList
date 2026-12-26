using System;
using System.Threading;
using System.Threading.Tasks;

namespace MarketShoppingList.Services;

/// <summary>
/// Runs background work for a window, keeping only the most recent start.
/// The window collects the result from Draw, so its state is only ever
/// touched on the render thread.
/// </summary>
public sealed class LatestTask<T> : IDisposable
{
    private Task<T>? task;
    private CancellationTokenSource cts = new();

    /// <summary>True until the result has been taken.</summary>
    public bool IsPending => this.task is not null;

    public void Dispose()
    {
        this.cts.Cancel();
        this.cts.Dispose();
    }

    /// <summary>Replaces any work still in flight; its result is dropped.</summary>
    public void Start(Func<CancellationToken, Task<T>> work)
    {
        this.Cancel();
        var ct = this.cts.Token;
        this.task = Task.Run(() => work(ct));
    }

    public void Cancel()
    {
        this.task = null;
        this.cts.Cancel();
        this.cts.Dispose();
        this.cts = new CancellationTokenSource();
    }

    /// <summary>
    /// Hands over a finished result once. <paramref name="error"/> is null on
    /// success; otherwise <paramref name="result"/> is default.
    /// </summary>
    public bool TryTake(out T? result, out Exception? error)
    {
        result = default;
        error = null;
        if (this.task is not { IsCompleted: true } finished)
            return false;

        this.task = null;
        if (finished.IsCompletedSuccessfully)
            result = finished.Result;
        else
            error = finished.Exception?.InnerException ?? new OperationCanceledException();
        return true;
    }
}
