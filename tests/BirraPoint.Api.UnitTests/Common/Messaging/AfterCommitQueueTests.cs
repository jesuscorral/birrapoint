using BirraPoint.Common.Messaging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BirraPoint.Api.UnitTests.Common.Messaging;

/// <summary>The scoped after-commit queue behind <see cref="IAfterCommit"/>: actions run once, in order, only after a
/// commit, and are dropped on rollback (R-108-2, R-108-8).</summary>
public sealed class AfterCommitQueueTests
{
    private static AfterCommitQueue Create() => new(NullLogger<AfterCommitQueue>.Instance);

    [Fact]
    public async Task ActionsRunInOrderAfterAFlushAndOnlyOnce()
    {
        var queue = Create();
        var order = new List<int>();
        var afterCommit = queue;
        afterCommit.Enqueue(() => { order.Add(1); return Task.CompletedTask; });
        afterCommit.Enqueue(() => { order.Add(2); return Task.CompletedTask; });

        Assert.True(queue.HasPending);
        Assert.Empty(order);

        await queue.FlushAsync();
        await queue.FlushAsync();

        Assert.Equal([1, 2], order);
        Assert.False(queue.HasPending);
    }

    [Fact]
    public async Task ClearedActionsNeverRun()
    {
        var queue = Create();
        var ran = false;
        ((IAfterCommit)queue).Enqueue(() => { ran = true; return Task.CompletedTask; });

        queue.Clear();
        await queue.FlushAsync();

        Assert.False(ran);
        Assert.False(queue.HasPending);
    }

    [Fact]
    public async Task AFailingActionDoesNotStopTheOthersOrThrow()
    {
        var queue = Create();
        var ran = false;
        var afterCommit = queue;
        afterCommit.Enqueue(() => throw new InvalidOperationException("push failed"));
        afterCommit.Enqueue(() => { ran = true; return Task.CompletedTask; });

        await queue.FlushAsync();

        Assert.True(ran);
    }

    [Fact]
    public async Task ActionsEnqueuedWhileFlushingWaitForTheNextCommit()
    {
        var queue = Create();
        var inner = false;
        ((IAfterCommit)queue).Enqueue(() =>
        {
            ((IAfterCommit)queue).Enqueue(() => { inner = true; return Task.CompletedTask; });
            return Task.CompletedTask;
        });

        await queue.FlushAsync();
        Assert.False(inner);
        Assert.True(queue.HasPending);

        await queue.FlushAsync();
        Assert.True(inner);
    }
}
