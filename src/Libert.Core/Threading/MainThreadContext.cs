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
    private readonly TimeSpan _sendTimeout;

    public MainThreadContext()
        : this(SendTimeout)
    {
    }

    internal MainThreadContext(TimeSpan sendTimeout)
    {
        if (sendTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(sendTimeout));
        _sendTimeout = sendTimeout;
    }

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
        _queue.Enqueue(new Work(callback, state));
    }

    /// <summary>
    /// Runs a callback now when the caller owns the thread, and otherwise queues it
    /// and waits for the pump to run it. A pump that never comes is an error, not a
    /// freeze: the wait gives up after <see cref="SendTimeout"/> and the queued
    /// callback is cancelled instead of running during a later pump.
    /// </summary>
    public override void Send(SendOrPostCallback callback, object? state)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (IsOwnerThread)
        {
            callback(state);
            return;
        }

        var operation = new SendOperation(callback, state);
        _queue.Enqueue(new Work(_ => operation.Run(), null));

        if (!operation.Completion.Wait(_sendTimeout))
        {
            operation.Abandon();
            throw new InvalidOperationException(
                "The owning thread did not pump the context in time.");
        }

        if (operation.Failure is { } thrown)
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

    private sealed class SendOperation
    {
        private readonly SendOrPostCallback _callback;
        private readonly object? _state;
        private readonly TaskCompletionSource<bool> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _status; // 0 = queued, 1 = running, 2 = abandoned

        public SendOperation(SendOrPostCallback callback, object? state)
        {
            _callback = callback;
            _state = state;
        }

        public Task Completion => _completion.Task;

        public Exception? Failure { get; private set; }

        public void Run()
        {
            // The compare-exchange is the linearization point: once a timeout
            // wins, a callback still queued on the owner thread cannot start.
            if (Interlocked.CompareExchange(ref _status, 1, 0) != 0)
            {
                _completion.TrySetResult(true);
                return;
            }

            try
            {
                _callback(_state);
            }
            catch (Exception exception)
            {
                Failure = exception;
            }
            finally
            {
                _completion.TrySetResult(true);
            }
        }

        public void Abandon()
        {
            Interlocked.CompareExchange(ref _status, 2, 0);
        }
    }

    private readonly record struct Work(
        SendOrPostCallback Callback, object? State);
}
