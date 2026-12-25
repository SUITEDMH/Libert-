using System.Collections.Concurrent;

namespace Libert.Core.Threading;

/// <summary>
/// A synchronization context that hands the work back to one thread: the one that
/// created it. Installing it makes every continuation after an <c>await</c> run
/// there again, which is what an engine with a single scene thread requires.
/// </summary>
/// <remarks>
/// Without it, awaiting a task completed by a pool thread resumes on that thread,
/// and the next call touching the scene is a violation the engine reports as
/// "caller thread can't call this function in this node". This type has no engine
/// dependency on purpose: the host installs it and pumps it from its own frame, and
/// the queue can be tested without a window.
/// </remarks>
public sealed class MainThreadContext : SynchronizationContext
{
    private readonly ConcurrentQueue<Work> _queue = new();
    private readonly int _ownerThread = Environment.CurrentManagedThreadId;

    /// <summary>True when the caller runs on the thread that owns this context.</summary>
    public bool IsOwnerThread => Environment.CurrentManagedThreadId == _ownerThread;

    /// <summary>Callbacks waiting for the next pump. Read-only, for diagnostics.</summary>
    public int PendingCount => _queue.Count;

    /// <summary>
    /// Queues a callback for the next pump. Never runs it here, whatever the
    /// calling thread: a continuation posted from the owner thread still runs on
    /// the owner thread, one frame later.
    /// </summary>
    public override void Post(SendOrPostCallback callback, object? state)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _queue.Enqueue(new Work(callback, state, null));
    }

    /// <summary>
    /// Runs a callback now when the caller owns the thread, and otherwise queues it
    /// and waits for the pump to run it. A pump that never comes is an error, not a
    /// freeze: the wait gives up after <see cref="SendTimeout"/>.
    /// </summary>
    public override void Send(SendOrPostCallback callback, object? state)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (IsOwnerThread)
        {
            callback(state);
            return;
        }

        using var done = new ManualResetEventSlim();
        var failure = new Exception[1];
        _queue.Enqueue(new Work(_ =>
        {
            try
            {
                callback(state);
            }
            catch (Exception exception)
            {
                failure[0] = exception;
            }
            finally
            {
                done.Set();
            }
        }, null, null));

        if (!done.Wait(SendTimeout))
            throw new InvalidOperationException(
                "The owning thread did not pump the context in time.");

        if (failure[0] is { } thrown)
            throw new InvalidOperationException(
                "The callback sent to the owning thread failed.", thrown);
    }

    /// <summary>
    /// Runs everything queued, in order, and returns how many callbacks ran. A
    /// callback that throws does not stop the others: the first failure is handed
    /// to <paramref name="onError"/>, or rethrown once the queue is empty.
    /// </summary>
    public int Drain(Action<Exception>? onError = null)
    {
        Exception? firstFailure = null;
        var ran = 0;
        while (_queue.TryDequeue(out var work))
        {
            ran++;
            try
            {
                work.Callback(work.State);
            }
            catch (Exception exception)
            {
                if (onError is not null)
                    onError(exception);
                else
                    firstFailure ??= exception;
            }
        }

        if (firstFailure is not null)
            throw firstFailure;

        return ran;
    }

    /// <summary>How long a cross-thread <see cref="Send"/> waits before giving up.</summary>
    public static TimeSpan SendTimeout { get; } = TimeSpan.FromSeconds(5);

    private readonly record struct Work(
        SendOrPostCallback Callback, object? State, object? Unused);
}
