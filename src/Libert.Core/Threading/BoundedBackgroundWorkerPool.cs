using Libert.Core.Results;

namespace Libert.Core.Threading;

/// <summary>Priority of a unit of background work. Priority is a queue policy,
/// not a promise about operating-system thread priority.</summary>
public enum BackgroundWorkPriority
{
    Low = 0,
    High = 1,
}

/// <summary>
/// A detached unit of background work. The completion task is completed by a
/// worker, but callers decide when to observe and apply its result. In
/// particular, observing a completed task never requires waiting on the worker.
/// </summary>
public sealed class BackgroundWork<T>
{
    private readonly Func<CancellationToken, T> _work;
    private readonly TaskCompletionSource<T> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _cancellation;
    private CancellationTokenRegistration _registration;
    private readonly object _sync = new();
    private int _state; // 0 = queued, 1 = running, 2 = finished
    private int _cleaned;

    internal BackgroundWork(
        Func<CancellationToken, T> work,
        BackgroundWorkPriority priority,
        CancellationToken cancellationToken,
        CancellationToken poolCancellationToken)
    {
        _work = work ?? throw new ArgumentNullException(nameof(work));
        Priority = priority;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, poolCancellationToken);
        _registration = cancellationToken.Register(Cancel);
        // Register can invoke Cancel synchronously for an already-cancelled
        // token, before the assignment above has completed.
        if (Volatile.Read(ref _cleaned) != 0)
            _registration.Dispose();
        if (IsCancellationRequested)
            Cancel();
    }

    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>The result is completed on a worker; no continuation is run inline.</summary>
    public Task<T> Completion => _completion.Task;

    public bool IsCompleted => _completion.Task.IsCompleted;

    internal BackgroundWorkPriority Priority { get; }

    internal bool IsCancelled =>
        _completion.Task.IsCanceled || IsCancellationRequested;

    private bool IsCancellationRequested
    {
        get
        {
            try
            {
                return _cancellation.IsCancellationRequested;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }
    }

    /// <summary>Requests cancellation. A running delegate observes the token at
    /// its own cancellation checkpoints; a queued delegate is never started.</summary>
    public void Cancel()
    {
        var cleanup = false;
        lock (_sync)
        {
            if (_state == 2)
                return;

            try
            {
                _cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The work has already finished and cleaned up its token source.
            }

            _completion.TrySetCanceled();
            if (_state == 0)
            {
                _state = 2;
                cleanup = true;
            }
        }

        if (cleanup)
            Cleanup();
    }

    internal void Run()
    {
        var cleanupBeforeRunning = false;
        lock (_sync)
        {
            if (_state != 0)
                return;

            if (IsCancellationRequested || _completion.Task.IsCanceled)
            {
                _state = 2;
                _completion.TrySetCanceled();
                cleanupBeforeRunning = true;
            }
            else
            {
                _state = 1;
            }
        }

        if (cleanupBeforeRunning)
        {
            Cleanup();
            return;
        }

        try
        {
            var value = _work(_cancellation.Token);
            _cancellation.Token.ThrowIfCancellationRequested();
            _completion.TrySetResult(value);
        }
        catch (OperationCanceledException) when (IsCancellationRequested)
        {
            _completion.TrySetCanceled();
        }
        catch (Exception exception)
        {
            _completion.TrySetException(exception);
        }
        finally
        {
            lock (_sync)
                _state = 2;
            Cleanup();
        }
    }

    private void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleaned, 1) != 0)
            return;

        _registration.Dispose();
        _cancellation.Dispose();
    }
}

/// <summary>
/// A bounded, prioritized and cooperatively cancellable background worker pool.
/// At most <see cref="WorkerCount"/> delegates run concurrently. The pool uses
/// the thread pool rather than creating an unbounded number of threads, and it
/// has no engine or Godot dependency.
/// </summary>
public sealed class BoundedBackgroundWorkerPool : IDisposable
{
    private readonly object _gate = new();
    private readonly PriorityQueue<WorkEntry, (int Priority, long Sequence)> _queue = new();
    private readonly Dictionary<Guid, RunningEntry> _running = [];
    private readonly CancellationTokenSource _poolCancellation = new();
    private readonly int _maxQueuedItems;
    private long _sequence;
    private bool _disposed;

    public BoundedBackgroundWorkerPool(
        int? workerCount = null,
        int maxQueuedItems = 128)
    {
        WorkerCount = workerCount ?? Math.Max(1, Environment.ProcessorCount - 1);
        if (WorkerCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(workerCount));
        if (maxQueuedItems <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxQueuedItems));
        _maxQueuedItems = maxQueuedItems;
    }

    public int WorkerCount { get; }

    public int QueuedCount
    {
        get
        {
            lock (_gate)
                return _queue.Count;
        }
    }

    public int RunningCount
    {
        get
        {
            lock (_gate)
                return _running.Count;
        }
    }

    /// <summary>
    /// Enqueues detached work. A full queue is refused instead of growing
    /// without bound; the caller can retain its synchronous fallback.
    /// </summary>
    public Result<BackgroundWork<T>> Enqueue<T>(
        Func<CancellationToken, T> work,
        BackgroundWorkPriority priority = BackgroundWorkPriority.Low,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        BackgroundWork<T> item;
        WorkEntry entry;
        lock (_gate)
        {
            if (_disposed)
            {
                return Result<BackgroundWork<T>>.Failure(new Error(
                    "background_work_pool_stopped",
                    "The background worker pool is stopped.",
                    ErrorSeverity.Error));
            }
            if (_queue.Count >= _maxQueuedItems)
            {
                return Result<BackgroundWork<T>>.Failure(new Error(
                    "background_work_pool_busy",
                    "The background worker queue is full.",
                    ErrorSeverity.Warning));
            }

            item = new BackgroundWork<T>(
                work, priority, cancellationToken, _poolCancellation.Token);
            if (item.IsCancelled)
                return Result<BackgroundWork<T>>.Success(item);

            entry = new WorkEntry(
                item.Id, item.Priority, () => item.IsCancelled, item.Run, item.Cancel);
            _queue.Enqueue(entry, (-(int)priority, _sequence++));
        }

        Schedule();
        return Result<BackgroundWork<T>>.Success(item);
    }

    /// <summary>
    /// Cancels queued and running work and prevents new work from being added.
    /// Running delegates must cooperate with their cancellation token.
    /// </summary>
    public void Dispose()
    {
        List<WorkEntry> entries;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            entries = [];
            while (_queue.TryDequeue(out var entry, out _))
                entries.Add(entry);
            entries.AddRange(_running.Values.Select(running => running.Entry));
        }

        _poolCancellation.Cancel();
        foreach (var entry in entries)
            entry.Cancel();
    }

    /// <summary>
    /// Stops the pool and waits for already running delegates to observe
    /// cancellation. It is intended for lifecycle calls outside a tick.
    /// </summary>
    public async Task StopAsync()
    {
        Dispose();
        Task[] running;
        lock (_gate)
            running = _running.Values.Select(item => item.Task).ToArray();
        if (running.Length > 0)
            await Task.WhenAll(running).ConfigureAwait(false);
    }

    private void Schedule()
    {
        lock (_gate)
            ScheduleLocked();
    }

    private void ScheduleLocked()
    {
        if (_disposed)
            return;

        while (_running.Count < WorkerCount && _queue.Count > 0)
        {
            if (!_queue.TryDequeue(out var entry, out _))
                break;
            if (entry.IsCancelled())
            {
                entry.Cancel();
                continue;
            }

            var task = Task.Run(() => RunEntry(entry));
            _running.Add(entry.Id, new RunningEntry(entry, task));
        }
    }

    private void RunEntry(WorkEntry entry)
    {
        try
        {
            entry.Run();
        }
        finally
        {
            lock (_gate)
            {
                _running.Remove(entry.Id);
                ScheduleLocked();
            }
        }
    }

    private sealed class WorkEntry
    {
        public WorkEntry(
            Guid id,
            BackgroundWorkPriority priority,
            Func<bool> isCancelled,
            Action run,
            Action cancel)
        {
            Id = id;
            Priority = priority;
            IsCancelled = isCancelled;
            Run = run;
            Cancel = cancel;
        }

        public Guid Id { get; }
        public BackgroundWorkPriority Priority { get; }
        public Func<bool> IsCancelled { get; }
        public Action Run { get; }
        public Action Cancel { get; }
    }

    private sealed record RunningEntry(WorkEntry Entry, Task Task);
}
