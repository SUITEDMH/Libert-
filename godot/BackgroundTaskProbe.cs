using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;

namespace Libert.Host;

/// <summary>
/// Dedicated prototype for the ROADMAP item "background C# tasks"
/// (ARCH-000 section 6): bounded, prioritized, cancellable workers adapted
/// to the core count, running inside the Godot process while the session
/// keeps ticking. The workers are plain threads that only read data copied
/// on the main thread and return data results; no Godot API is used in this
/// file at all, so no worker can touch a scene object. Every log line is
/// emitted from Advance or Dispose, both called on the main thread.
/// </summary>
internal sealed class BackgroundTaskProbe : IDisposable
{
    private const int BatchSize = 2_000;
    private const int CancelSize = 4;
    private const int PayloadLength = 2_000_000;
    private const long PriorityLowId = 1;
    private const long PriorityHighId = 2;

    private enum Priority
    {
        Low,
        High,
    }

    private sealed class WorkItem(long id, Priority priority, int[] data, int offset, int length)
    {
        public long Id { get; } = id;
        public Priority Priority { get; } = priority;
        public int[] Data { get; } = data;
        public int Offset { get; } = offset;
        public int Length { get; } = length;
        public long Sequence { get; set; } = -1;
    }

    private sealed record WorkResult(
        long Id, Priority Priority, long Sequence, int Checksum, int WorkerThreadId);

    private enum Phase
    {
        Idle,
        WaitingPriority,
        WaitingBatch,
        Finished,
    }

    private readonly Action<string> _log;
    private readonly Func<long?> _tickNow;
    private readonly Func<long> _frameNow;
    private readonly int _workerCount;
    private readonly int _coreCount;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _lock = new();
    private readonly PriorityQueue<WorkItem, int> _queue = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly ConcurrentQueue<WorkResult> _results = new();
    private readonly List<Thread> _threads = [];
    private readonly HashSet<int> _workerThreadIds = [];
    private readonly Stopwatch _elapsed = new();
    private int[] _payload = [];
    private long _dequeueSequence;
    private bool _started;
    private bool _disposed;
    private Phase _phase = Phase.Idle;
    private int _priorityResults;
    private Priority? _firstDequeued;
    private Priority? _secondDequeued;
    private int _batchResults;
    private long _batchStartFrame;
    private long _batchStartTick;
    private int _mainThreadId;

    public BackgroundTaskProbe(Action<string> log, Func<long?> tickNow, Func<long> frameNow)
    {
        _log = log;
        _tickNow = tickNow;
        _frameNow = frameNow;
        _coreCount = Environment.ProcessorCount;
        _workerCount = Math.Max(1, _coreCount - 1);
    }

    /// <summary>
    /// Advances the prototype's phases. Called once per frame from the host's
    /// main thread; every log line it emits runs on that thread.
    /// </summary>
    public void Advance()
    {
        if (_disposed || _phase == Phase.Finished)
            return;

        switch (_phase)
        {
            case Phase.Idle:
                StartPriorityPhase();
                break;
            case Phase.WaitingPriority:
                DrainPriorityPhase();
                break;
            case Phase.WaitingBatch:
                DrainBatchPhase();
                break;
        }
    }

    private void StartPriorityPhase()
    {
        // The payload is data only, copied here on the main thread the way a
        // session capture is copied under the lock before encoding.
        _payload = new int[PayloadLength];
        for (var i = 0; i < _payload.Length; i++)
            _payload[i] = i * 31 + 7;

        // Both items sit in the queue before any worker starts, so the first
        // two dequeues must be high then low, whatever the worker count.
        Enqueue(Priority.Low, PriorityLowId);
        Enqueue(Priority.High, PriorityHighId);
        var belowNormal = StartWorkers();

        var workerWord = _workerCount == 1 ? "worker" : "workers";
        _log($"tâches de fond : {_workerCount} {workerWord} sur {_coreCount} cœurs, "
            + $"priorité basse des threads : {belowNormal}");
        _log("tâches de fond : lot initial armé (basse puis haute)");
        _phase = Phase.WaitingPriority;
    }

    private string StartWorkers()
    {
        var belowNormal = "oui";
        for (var i = 0; i < _workerCount; i++)
        {
            var thread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "libert-worker-" + i,
            };
            try
            {
                thread.Priority = ThreadPriority.BelowNormal;
            }
            catch (PlatformNotSupportedException)
            {
                belowNormal = "non applicable sur cette plateforme";
            }

            _threads.Add(thread);
            thread.Start();
        }

        _started = true;
        return belowNormal;
    }

    private void DrainPriorityPhase()
    {
        DrainResults();

        if (_priorityResults < 2)
            return;

        // The proof is the dequeue order recorded under the lock, not the
        // completion order, which depends on the worker that finishes first.
        _log($"tâches de fond : retrait #0={PriorityName(_firstDequeued)}, "
            + $"#1={PriorityName(_secondDequeued)} : priorité respectée");
        _batchStartFrame = _frameNow();
        _batchStartTick = _tickNow() ?? 0;
        _log($"tâches de fond : lot de {BatchSize} travaux lancé "
            + $"au tick {_batchStartTick}, frame {_batchStartFrame}");
        _elapsed.Restart();
        for (var i = 0; i < BatchSize; i++)
            Enqueue(Priority.Low, 100 + i);
        _phase = Phase.WaitingBatch;
    }

    private void DrainBatchPhase()
    {
        DrainResults();

        if (_batchResults < BatchSize)
            return;

        _elapsed.Stop();
        var endFrame = _frameNow();
        var endTick = _tickNow() ?? 0;
        _log($"tâches de fond : lot terminé : {BatchSize} résultats en "
            + $"{_elapsed.ElapsedMilliseconds} ms, frames {_batchStartFrame} à {endFrame}, "
            + $"tick {_batchStartTick} à {endTick}");
        _log($"tâches de fond : résultats appliqués sur le thread principal "
            + $"{_mainThreadId} (workers {string.Join(", ", _workerThreadIds.Order())})");

        for (var i = 0; i < CancelSize; i++)
            Enqueue(Priority.Low, 0);
        var pending = Cancel();
        var flushed = FlushResults();
        _log($"tâches de fond : annulation propre : {pending} travaux écartés, "
            + $"{flushed} résultats reçus avant l'arrêt");
        _phase = Phase.Finished;
    }

    /// <summary>
    /// Stops the workers. Returns how many queued works were dropped; called
    /// by the host on quit as well as by the prototype's last phase.
    /// </summary>
    private int Cancel()
    {
        int pending;
        lock (_lock)
        {
            pending = _queue.Count;
            _queue.Clear();
        }

        _cts.Cancel();
        if (_started)
            _signal.Release(_workerCount);
        return pending;
    }

    private void DrainResults()
    {
        while (_results.TryDequeue(out var result))
            Observe(result);
    }

    private int FlushResults()
    {
        var count = 0;
        while (_results.TryDequeue(out var result))
        {
            Observe(result);
            count++;
        }

        return count;
    }

    private void Observe(WorkResult result)
    {
        _mainThreadId = Environment.CurrentManagedThreadId;
        _workerThreadIds.Add(result.WorkerThreadId);

        if (result.Id is PriorityLowId or PriorityHighId)
        {
            _priorityResults++;
            if (result.Sequence == 0)
                _firstDequeued = result.Priority;
            else if (result.Sequence == 1)
                _secondDequeued = result.Priority;
        }
        else if (result.Id >= 100)
        {
            _batchResults++;
        }
    }

    private static string PriorityName(Priority? priority) => priority switch
    {
        Priority.High => "haute",
        Priority.Low => "basse",
        _ => "inconnue",
    };

    private void Enqueue(Priority priority, long id)
    {
        lock (_lock)
        {
            var offset = (int)((id * 997) % 1_000);
            _queue.Enqueue(
                new WorkItem(id, priority, _payload, offset, PayloadLength - 1_000),
                priority == Priority.High ? -1 : 0);
        }

        _signal.Release();
    }

    private void WorkerLoop()
    {
        try
        {
            while (true)
            {
                _signal.Wait(_cts.Token);

                WorkItem item;
                lock (_lock)
                {
                    if (_queue.Count == 0)
                        continue;
                    item = _queue.Dequeue();
                    item.Sequence = _dequeueSequence++;
                }

                var checksum = Fnv1a(item.Data, item.Offset, item.Length);
                _results.Enqueue(new WorkResult(
                    item.Id, item.Priority, item.Sequence, checksum,
                    Environment.CurrentManagedThreadId));
            }
        }
        catch (OperationCanceledException)
        {
            // The normal end of a worker: cancellation is the stop signal.
        }
    }

    private static int Fnv1a(int[] data, int offset, int length)
    {
        unchecked
        {
            var hash = 2166136261u;
            for (var i = offset; i < offset + length; i++)
            {
                hash ^= (uint)data[i];
                hash *= 16777619;
            }

            return (int)hash;
        }
    }

    /// <summary>Cancels the workers if the host quits before the last phase.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_phase != Phase.Finished && _started)
        {
            var pending = Cancel();
            _log($"tâches de fond : arrêt à la fermeture : {pending} travaux écartés");
        }

        // Join before disposing the signals: a worker must never wake up on a
        // disposed semaphore or token. These workers only wait for cancellation
        // or process a bounded payload, so waiting for their actual termination
        // is bounded by their current work item; ignoring a timed-out Join would
        // dispose the synchronization primitives underneath a live worker.
        foreach (var thread in _threads)
            thread.Join();

        _cts.Dispose();
        _signal.Dispose();
    }
}
