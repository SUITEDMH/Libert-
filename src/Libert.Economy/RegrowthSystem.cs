using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Core.Results;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Economy;

/// <summary>
/// The ground filling up again: every node below its capacity gains one unit each
/// time the system runs, which the era's interval decides.
/// </summary>
/// <remarks>
/// A node picked clean is gone from the store before this ever sees it, so it does not
/// come back: the ground stays bare where it was emptied. Only a node left with
/// something fills up again, which makes the rule readable in play: take everything
/// and you lose the bush, leave one and it grows back.
/// </remarks>
public sealed class RegrowthSystem(EntityStore store, SimulationDuration? interval = null)
    : ISimulationSystem
{
    /// <summary>Ten simulated seconds between two growths, unless the host says otherwise.</summary>
    public static SimulationDuration DefaultInterval { get; } =
        new(10 * TimeSpan.TicksPerSecond);

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("world.regrowth"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Low,
        interval ?? DefaultInterval);

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        foreach (var id in store.With<ResourceNode>())
        {
            var node = store.Get<ResourceNode>(id);
            if (node.IsFailure || node.Value.IsFull)
                continue;

            store.Set(id, node.Value with { Quantity = node.Value.Quantity + 1 });
        }

        return SystemExecutionResult.Completed();
    }
}
