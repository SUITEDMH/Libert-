using Libert.Core.Threading;
using Xunit;

namespace Libert.Core.Tests;

/// <summary>
/// The context that hands continuations back to one thread. What matters: nothing
/// runs off the owning thread, nothing is lost, and one failing callback does not
/// take the pump down with it.
/// </summary>
public sealed class MainThreadContextTests
{
    [Fact]
    public void PostedWork_RunsOnTheNextPumpInOrder()
    {
        var context = new MainThreadContext();
        var order = new List<int>();

        for (var index = 0; index < 5; index++)
        {
            var captured = index;
            context.Post(_ => order.Add(captured), null);
        }

        Assert.Empty(order);
        Assert.Equal(5, context.PendingCount);
        Assert.Equal(5, context.Drain());
        Assert.Equal([0, 1, 2, 3, 4], order);
        Assert.Equal(0, context.PendingCount);
    }

    [Fact]
    public void PostedWork_IsNotRunInlineEvenFromTheOwningThread()
    {
        var context = new MainThreadContext();
        var ran = false;

        context.Post(_ => ran = true, null);

        Assert.False(ran);
        context.Drain();
        Assert.True(ran);
    }

    [Fact]
    public void AStateObject_ReachesItsCallback()
    {
        var context = new MainThreadContext();
        object? seen = null;

        context.Post(state => seen = state, "charge");
        context.Drain();

        Assert.Equal("charge", seen);
    }

    /// <summary>
    /// One continuation throwing must not stop the ones behind it, or a single bad
    /// step would freeze every pending save and view update.
    /// </summary>
    [Fact]
    public void AFailingCallback_DoesNotStopTheOthers()
    {
        var context = new MainThreadContext();
        var ran = new List<string>();
        var failures = new List<Exception>();

        context.Post(_ => ran.Add("premier"), null);
        context.Post(_ => throw new InvalidOperationException("boum"), null);
        context.Post(_ => ran.Add("troisième"), null);

        var count = context.Drain(failures.Add);

        Assert.Equal(3, count);
        Assert.Equal(["premier", "troisième"], ran);
        var failure = Assert.Single(failures);
        Assert.Equal("boum", failure.Message);
    }

    /// <summary>Without a handler the first failure is rethrown, after the queue ran.</summary>
    [Fact]
    public void AFailingCallback_IsRethrownWhenNobodyListens()
    {
        var context = new MainThreadContext();
        var ran = false;
        context.Post(_ => throw new InvalidOperationException("boum"), null);
        context.Post(_ => ran = true, null);

        var thrown = Assert.Throws<InvalidOperationException>(() => context.Drain());

        Assert.Equal("boum", thrown.Message);
        Assert.True(ran, "les callbacks suivants doivent avoir tourné avant le renvoi");
    }

    [Fact]
    public void SendFromTheOwningThread_RunsImmediately()
    {
        var context = new MainThreadContext();
        var ran = false;

        context.Send(_ => ran = true, null);

        Assert.True(ran);
        Assert.Equal(0, context.PendingCount);
    }

    /// <summary>
    /// A callback sent from another thread runs on the owning thread once it pumps,
    /// and the sender waits for that: this is the exact shape of an engine call
    /// requested from a background save.
    /// </summary>
    [Fact]
    public void SendFromAnotherThread_RunsOnTheOwningThread()
    {
        var context = new MainThreadContext();
        var owner = Environment.CurrentManagedThreadId;
        var ranOn = 0;
        var senderArrived = new ManualResetEventSlim();
        var senderDone = new ManualResetEventSlim();

        var worker = new Thread(() =>
        {
            senderArrived.Set();
            context.Send(_ => ranOn = Environment.CurrentManagedThreadId, null);
            senderDone.Set();
        });
        worker.Start();

        Assert.True(senderArrived.Wait(TimeSpan.FromSeconds(5)), "le thread n'a pas démarré");
        Assert.True(SpinWait.SpinUntil(() => context.PendingCount == 1,
            TimeSpan.FromSeconds(5)), "le callback n'a pas été mis en file");
        context.Drain();
        Assert.True(senderDone.Wait(TimeSpan.FromSeconds(5)), "l'envoi n'a pas rendu la main");
        worker.Join(TimeSpan.FromSeconds(5));

        Assert.Equal(owner, ranOn);
    }

    [Fact]
    public void SendTimeout_DoesNotRunTheQueuedCallbackLater()
    {
        var context = new MainThreadContext(TimeSpan.FromMilliseconds(20));
        var callbackRuns = 0;
        Exception? failure = null;
        using var senderDone = new ManualResetEventSlim();

        var sender = new Thread(() =>
        {
            try
            {
                context.Send(_ => Interlocked.Increment(ref callbackRuns), null);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                senderDone.Set();
            }
        });
        sender.Start();

        Assert.True(senderDone.Wait(TimeSpan.FromSeconds(5)), "Le sender n'a pas expiré.");
        Assert.True(sender.Join(TimeSpan.FromSeconds(5)), "Le sender ne s'est pas arrêté.");
        Assert.IsType<InvalidOperationException>(failure);

        var errors = new List<Exception>();
        context.Drain(errors.Add);

        Assert.Equal(0, callbackRuns);
        Assert.Empty(errors);
    }

    [Fact]
    public void DrainOnAnEmptyQueue_DoesNothing()
    {
        var context = new MainThreadContext();

        Assert.Equal(0, context.Drain());
        Assert.Equal(0, context.PendingCount);
    }
}
