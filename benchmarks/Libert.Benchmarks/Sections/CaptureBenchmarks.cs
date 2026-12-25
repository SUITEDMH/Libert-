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
        var store = BuildStore(count, out _);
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
    }

    Console.WriteLine();
    }
}
