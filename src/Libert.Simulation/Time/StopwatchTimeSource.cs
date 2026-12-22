using System.Diagnostics;

namespace Libert.Simulation.Time;

/// <summary>Production monotonic time source backed by Stopwatch.</summary>
public sealed class StopwatchTimeSource : IMonotonicTimeSource
{
    public long GetTimestamp() => Stopwatch.GetTimestamp();

    public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
        => Stopwatch.GetElapsedTime(startingTimestamp, endingTimestamp);
}
