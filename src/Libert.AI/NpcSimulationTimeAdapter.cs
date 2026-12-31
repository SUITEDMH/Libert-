using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.AI;

/// <summary>The exact logical ticks and fractional remainder produced by a conversion.</summary>
public readonly record struct NpcSimulationTimeConversion(
    long LogicalTicks,
    long Remainder);

/// <summary>
/// Converts engine 100-nanosecond ticks to the pure NPC clock without
/// floating-point rounding. The remainder is a numerator over
/// <see cref="TimeSpan.TicksPerSecond"/> and must be carried by the caller.
/// </summary>
public static class NpcSimulationTimeAdapter
{
    public static Result<NpcSimulationTimeConversion> Convert(
        SimulationDuration delta, long remainder)
    {
        if (delta.IsNegative)
            return Failure("ai.npc_time_negative", "Simulation time cannot be negative.");
        if (remainder < 0 || remainder >= TimeSpan.TicksPerSecond)
            return Failure(
                "ai.npc_time_remainder_invalid", "The time remainder is out of range.");

        var total = (Int128)remainder
            + (Int128)delta.Ticks * NpcSimulationCadence.TicksPerSecond;
        var logical = total / TimeSpan.TicksPerSecond;
        if (logical > (Int128)long.MaxValue)
            return Failure("ai.npc_time_overflow", "The logical duration is too large.");

        return Result<NpcSimulationTimeConversion>.Success(
            new NpcSimulationTimeConversion(
                (long)logical, (long)(total % TimeSpan.TicksPerSecond)));
    }

    private static Result<NpcSimulationTimeConversion> Failure(string code, string message)
        => Result<NpcSimulationTimeConversion>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
