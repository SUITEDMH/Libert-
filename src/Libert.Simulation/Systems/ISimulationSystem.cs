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

    ValueTask<Result> StopAsync(CancellationToken cancellationToken);
}
