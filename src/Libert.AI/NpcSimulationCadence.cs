namespace Libert.AI;

/// <summary>
/// Cadence of the pure NPC vertical slice. One logical tick is 1/60 of a
/// simulated second; no wall-clock or scheduler state is hidden here.
/// </summary>
public static class NpcSimulationCadence
{
    public const long TicksPerSecond = 60;
    public const long DetailedTickTicks = 1;
    public const long IntermediateBatchTicks = 4;
    public const long AggregatedBatchTicks = TicksPerSecond;

    public static long For(NpcSimulationLevel level)
        => level switch
        {
            NpcSimulationLevel.Detailed => DetailedTickTicks,
            NpcSimulationLevel.Intermediate => IntermediateBatchTicks,
            NpcSimulationLevel.Aggregated => AggregatedBatchTicks,
            _ => throw new ArgumentOutOfRangeException(nameof(level))
        };
}

/// <summary>The three simulation granularities of the NPC vertical slice.</summary>
public enum NpcSimulationLevel : byte
{
    Detailed = 0,
    Intermediate = 1,
    Aggregated = 2
}
