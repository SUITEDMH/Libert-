using Libert.Core.Threading;

namespace Libert.Core.Tests.Threading;

public sealed class BoundedBackgroundWorkerPoolTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Pool_LimitsConcurrencyAndKeepsTheQueueBounded()
    {
        using var release = new ManualResetEventSlim();
        using var started = new CountdownEvent(2);
        var active = 0;
        var maximumActive = 0;
        var maximumGate = new object();
        var pool = new BoundedBackgroundWorkerPool(workerCount: 2, maxQueuedItems: 2);
        try
        {
            var works = new List<BackgroundWork<int>>();
            for (var index = 0; index < 4; index++)
            {
                var currentIndex = index;
                var enqueued = pool.Enqueue<int>(_ =>
                {
                    var current = Interlocked.Increment(ref active);
                    lock (maximumGate)
                        maximumActive = Math.Max(maximumActive, current);
                    if (currentIndex < 2)
                        started.Signal();
                    if (!release.Wait(Patience))
                        throw new TimeoutException("The test did not release the workers.");
                    Interlocked.Decrement(ref active);
                    return currentIndex;
                });
                Assert.True(enqueued.IsSuccess, enqueued.Error?.Message);
                works.Add(enqueued.Value);
            }

            // Two work items are running and the other two fill the queue.
            Assert.True(started.Wait(Patience), "The configured workers did not start.");
            Assert.Equal(2, pool.RunningCount);
            Assert.Equal(2, pool.QueuedCount);
            var refused = pool.Enqueue(_ => 99);
            Assert.True(refused.IsFailure);
            Assert.Equal("background_work_pool_busy", refused.Error?.Code);

            release.Set();
            await Task.WhenAll(works.Select(work => work.Completion))
                .WaitAsync(Patience);
            Assert.True(maximumActive <= 2);
            Assert.Equal(0, pool.RunningCount);
            Assert.Equal(0, pool.QueuedCount);
        }
        finally
        {
            release.Set();
            await pool.StopAsync().WaitAsync(Patience);
        }
    }

    [Fact]
    public async Task Pool_DequeuesHighPriorityBeforeLowPriority()
    {
        using var releaseBlocker = new ManualResetEventSlim();
        using var blockerStarted = new ManualResetEventSlim();
        var order = new List<int>();
        var orderGate = new object();
        var pool = new BoundedBackgroundWorkerPool(workerCount: 1, maxQueuedItems: 2);
        try
        {
            var blocker = pool.Enqueue<int>(_ =>
            {
                blockerStarted.Set();
                releaseBlocker.Wait(Patience);
                return 0;
            }, BackgroundWorkPriority.High);
            Assert.True(blocker.IsSuccess, blocker.Error?.Message);
            Assert.True(blockerStarted.Wait(Patience), "The blocker did not start.");

            var low = pool.Enqueue<int>(_ =>
            {
                lock (orderGate)
                    order.Add(1);
                return 1;
            }, BackgroundWorkPriority.Low);
            var high = pool.Enqueue<int>(_ =>
            {
                lock (orderGate)
                    order.Add(2);
                return 2;
            }, BackgroundWorkPriority.High);
            Assert.True(low.IsSuccess, low.Error?.Message);
            Assert.True(high.IsSuccess, high.Error?.Message);

            releaseBlocker.Set();
            await Task.WhenAll(blocker.Value.Completion, low.Value.Completion, high.Value.Completion)
                .WaitAsync(Patience);
            Assert.Equal([2, 1], order);
        }
        finally
        {
            releaseBlocker.Set();
            await pool.StopAsync().WaitAsync(Patience);
        }
    }

    [Fact]
    public async Task Pool_CancellationDropsQueuedWorkAndStopsRunningWork()
    {
        using var runningStarted = new ManualResetEventSlim();
        var pool = new BoundedBackgroundWorkerPool(workerCount: 1, maxQueuedItems: 2);
        var running = pool.Enqueue<int>(token =>
        {
            runningStarted.Set();
            token.WaitHandle.WaitOne();
            token.ThrowIfCancellationRequested();
            return 1;
        });
        Assert.True(running.IsSuccess, running.Error?.Message);
        Assert.True(runningStarted.Wait(Patience), "The running work did not start.");

        var queued = pool.Enqueue(_ => 2);
        Assert.True(queued.IsSuccess, queued.Error?.Message);
        queued.Value.Cancel();
        Assert.True(queued.Value.Completion.IsCanceled);

        await pool.StopAsync().WaitAsync(Patience);
        Assert.True(running.Value.Completion.IsCanceled);
        Assert.Equal(0, pool.QueuedCount);
        Assert.Equal(0, pool.RunningCount);
    }

    [Fact]
    public async Task Pool_PreCancelledTokenReturnsCancelledWork()
    {
        using var pool = new BoundedBackgroundWorkerPool(workerCount: 1);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var enqueued = pool.Enqueue(_ => 1, cancellationToken: cancellation.Token);

        Assert.True(enqueued.IsSuccess, enqueued.Error?.Message);
        Assert.True(enqueued.Value.Completion.IsCanceled);
        await pool.StopAsync().WaitAsync(Patience);
    }

    [Fact]
    public void Pool_RefusesNewWorkAfterStop()
    {
        var pool = new BoundedBackgroundWorkerPool(workerCount: 1);
        pool.Dispose();

        var enqueued = pool.Enqueue(_ => 1);

        Assert.True(enqueued.IsFailure);
        Assert.Equal("background_work_pool_stopped", enqueued.Error?.Code);
    }

    [Fact]
    public void Pool_DefaultWorkerCountLeavesOneCoreForTheLogicalThread()
    {
        using var pool = new BoundedBackgroundWorkerPool();

        Assert.Equal(Math.Max(1, Environment.ProcessorCount - 1), pool.WorkerCount);
    }
}
