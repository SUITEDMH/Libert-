using System.Reflection;
using Libert.Host;

namespace Libert.Robustness.Tests;

/// <summary>
/// The probe owns plain threads and synchronization primitives. A timed-out
/// Join must not become permission to dispose those primitives under a worker.
/// </summary>
public sealed class BackgroundTaskProbeDisposalTests
{
    [Fact]
    public void Dispose_DoesNotReturnWhileAWorkerIsStillAlive()
    {
        using var probe = new BackgroundTaskProbe(_ => { }, () => 0L, () => 0L);
        var type = typeof(BackgroundTaskProbe);
        var threads = (List<Thread>)type
            .GetField("_threads", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(probe)!;
        type.GetField("_started", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(probe, true);

        using var release = new ManualResetEventSlim();
        using var blockerStarted = new ManualResetEventSlim();
        using var disposeDone = new ManualResetEventSlim();
        Exception? disposeFailure = null;
        var blocker = new Thread(() =>
        {
            blockerStarted.Set();
            release.Wait();
        })
        {
            IsBackground = true,
            Name = "libert-worker-disposal-test",
        };
        blocker.Start();
        Assert.True(blockerStarted.Wait(TimeSpan.FromSeconds(5)),
            "The controlled worker did not start.");
        threads.Add(blocker);

        var disposer = new Thread(() =>
        {
            try
            {
                probe.Dispose();
            }
            catch (Exception exception)
            {
                disposeFailure = exception;
            }
            finally
            {
                disposeDone.Set();
            }
        })
        {
            IsBackground = true,
            Name = "libert-probe-dispose-test",
        };
        disposer.Start();

        try
        {
            // The old Join(2_000) returns during this window with the blocker
            // still alive. A correct Dispose remains here until release.Set().
            var returnedWhileAlive = disposeDone.Wait(TimeSpan.FromMilliseconds(2_500))
                && blocker.IsAlive;

            release.Set();
            Assert.True(blocker.Join(TimeSpan.FromSeconds(5)),
                "The controlled worker did not stop.");
            Assert.True(disposeDone.Wait(TimeSpan.FromSeconds(5)),
                "Dispose did not finish after the worker stopped.");
            Assert.True(disposer.Join(TimeSpan.FromSeconds(5)),
                "The Dispose thread did not stop.");
            Assert.Null(disposeFailure);
            Assert.False(returnedWhileAlive,
                "Dispose returned while a worker thread was still alive.");
        }
        finally
        {
            release.Set();
            if (blocker.IsAlive)
                blocker.Join(TimeSpan.FromSeconds(5));
            if (disposer.IsAlive)
                disposer.Join(TimeSpan.FromSeconds(5));
        }
    }
}
