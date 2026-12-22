using Libert.Core.Results;

namespace Libert.Simulation.Systems;

/// <summary>
/// Simulation systems execute synchronously on the scheduler thread.
/// Initialization and shutdown may perform asynchronous preparation/cleanup.
/// Implementations must not access Godot scene objects from background workers.
/// </summary>
public interface ISimulationSystem
{
    SystemDescriptor Descriptor { get; }

    ValueTask<Result> InitializeAsync(CancellationToken cancellationToken);

    SystemExecutionResult Execute(in SimulationStepContext context);

    /// <summary>
    /// Releases the system. It is called whenever InitializeAsync was called, even if
    /// that failed or was cancelled, and once more if it fails and the stop is retried.
    /// </summary>
    ValueTask<Result> StopAsync(CancellationToken cancellationToken);
}
