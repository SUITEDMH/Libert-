using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;

namespace Libert.Simulation.Sessions;

/// <summary>Outcome of a save.</summary>
/// <param name="Instant">Simulated instant that was captured.</param>
/// <param name="Duration">Real time from the capture to the answer of the writer.</param>
/// <param name="Failure">Null if the save is written for good.</param>
public sealed record SessionSaveReport(
    SnapshotKind Kind,
    SimulationInstant Instant,
    TimeSpan Duration,
    Error? Failure)
{
    public bool IsSuccess => Failure is null;
}
