using System.Diagnostics;
using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.World;
using static Libert.Benchmarks.Program;

namespace Libert.Benchmarks;

internal static class CaptureBenchmarks
{
    public static void Run()
    {
    Console.WriteLine("EntityStoreSystem capture/restore (whole store)");
    foreach (var count in new[] { 100, 1_000, 10_000 })
    {
        var store = BuildStore(count, out var ids);
        var system = new EntityStoreSystem(store, NewRegistry());
        string? captured = null;
        object? raw = null;

        // SES-022: the raw copy is what runs while the session lock is
        // held; the encoding runs later, off the lock.
        Report($"  CaptureRawState (in lock)  N={count,6}",
            MedianOf(10, 2, () => raw = system.CaptureRawState()),
            1);
        if (raw is null)
            throw new InvalidOperationException("Raw capture produced nothing.");

        Report($"  CaptureState (total)       N={count,6}",
            MedianOf(10, 2, () => captured = system.CaptureState()),
            1);
        if (captured is null)
            throw new InvalidOperationException("Capture produced nothing.");

        var size = System.Text.Encoding.UTF8.GetByteCount(captured);
        Console.WriteLine(
            $"    capture size N={count,6}: {size} bytes");

        Report($"  EncodeState (off lock)     N={count,6}",
            MedianOf(10, 2, () => captured = system.EncodeState(raw!)),
            1);

        Report($"  RestoreState               N={count,6}",
            MedianOfRestore(captured), 1);

        var selectedIds = ids.Take(Math.Max(1, count / 100)).ToArray();
        Report($"  ReadCapturedState (complete) N={count,6}",
            MedianOf(25, 5, () => { _ = system.ReadCapturedState(captured); }), 1);

        var decoded = system.ReadCapturedState(captured);
        if (decoded.IsFailure)
            throw new InvalidOperationException(decoded.Error?.Message);
        Report($"  RestoreSelected (identical) N={count,6}",
            MedianOf(10, 2, () =>
            {
                var restored = system.RestoreSelected(decoded.Value, ids);
                if (restored.IsFailure)
                    throw new InvalidOperationException(restored.Error?.Message);
            }), 1);
        Report($"  ReadCapturedState (selected) N={count,6}, {selectedIds.Length} entités",
            MedianOf(25, 5, () => { _ = system.ReadCapturedState(captured, selectedIds); }), 1);
    }

    Console.WriteLine();
    }
}
