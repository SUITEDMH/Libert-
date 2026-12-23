using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.AI;

/// <summary>
/// The first physiological simulation system: every simulated second, each
/// character carrying <see cref="Needs"/> gets a little hungrier and a
/// little more tired, clamped at the bounds. Characters without needs are
/// untouched — needing is an explicit opt-in by the composition. All state
/// lives in the components, so the entity store captures it with the rest.
/// </summary>
public sealed class NeedsSystem : ISimulationSystem
{
    public const int HungerPerRun = 1;
    public const int EnergyPerRun = 1;

    private readonly EntityStore _store;

    public NeedsSystem(EntityStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("ai.needs"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Normal,
        interval: new SimulationDuration(TimeSpan.TicksPerSecond));

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        foreach (var id in _store.With<Needs>())
        {
            var current = _store.Get<Needs>(id);
            if (current.IsFailure)
                return SystemExecutionResult.Failed(current.Error!);

            var updated = current.Value with
            {
                Hunger = Math.Clamp(
                    current.Value.Hunger + HungerPerRun, 0, Needs.MaxValue),
                Energy = Math.Clamp(
                    current.Value.Energy - EnergyPerRun, 0, Needs.MaxValue)
            };
            var stored = _store.Set(id, updated);
            if (stored.IsFailure)
                return SystemExecutionResult.Failed(stored.Error!);
        }

        return SystemExecutionResult.Completed();
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
