using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Simulation.Systems;

/// <summary>Immutable inputs shared by systems for one simulation step.</summary>
public readonly record struct SimulationStepContext
{
    public SessionId SessionId { get; }
    public long TickIndex { get; }
    public SimulationInstant Instant { get; }

    /// <summary>
    /// Simulated time the system has to handle, up to the end of this tick: the time
    /// since the end of its last completed run. It is the fixed step of the session
    /// for a system that runs on every tick.
    /// </summary>
    public SimulationDuration Delta { get; }

    public SimulationStepContext(
        SessionId sessionId,
        long tickIndex,
        SimulationInstant instant,
        SimulationDuration delta)
    {
        if (sessionId.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(sessionId));
        if (tickIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(tickIndex));
        if (instant.Ticks < 0)
            throw new ArgumentOutOfRangeException(nameof(instant),
                "The simulation instant cannot be negative.");
        if (delta.IsNegative)
            throw new ArgumentOutOfRangeException(nameof(delta));

        SessionId = sessionId;
        TickIndex = tickIndex;
        Instant = instant;
        Delta = delta;
    }
}
