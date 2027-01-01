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
public sealed class NeedsSystem : ISimulationSystem, INpcNeedsCommandOwner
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
        // Canonical NPCs are decayed by NpcObjectiveSystem once per 60 logical
        // ticks, immediately before their objective effects. Other needs-owned
        // characters keep the original one-second cadence.
        var canonical = _store.With<NpcCanonicalSimulation>().ToHashSet();
        var objectives = _store.With<NpcObjectiveRuntimeState>().ToHashSet();
        foreach (var id in _store.With<Needs>())
        {
            if (canonical.Contains(id) && objectives.Contains(id))
                continue;

            var current = _store.Get<Needs>(id);
            if (current.IsFailure)
                return SystemExecutionResult.Failed(current.Error!);

            var updated = ApplyDecay(current.Value);
            var stored = _store.Set(id, updated);
            if (stored.IsFailure)
                return SystemExecutionResult.Failed(stored.Error!);
        }

        return SystemExecutionResult.Completed();
    }

    /// <summary>One physiological decay step, shared by both runtime paths.</summary>
    public static Needs ApplyDecay(Needs needs) => new(
        Math.Clamp(needs.Hunger + HungerPerRun, 0, Needs.MaxValue),
        Math.Clamp(needs.Energy - EnergyPerRun, 0, Needs.MaxValue));

    /// <summary>
    /// Applies a batch of objective effects as one owner-owned transition.
    /// All effects are validated before the single store write, so a refused
    /// batch cannot leave a partial physiological update.
    /// </summary>
    public Result<Needs> ApplyCommands(
        EntityId entity, IReadOnlyList<NpcNeedsEffect> effects)
    {
        ArgumentNullException.ThrowIfNull(effects);
        foreach (var effect in effects)
        {
            if (effect.HungerDelta is < NpcObjectiveRules.MinEffectDelta
                or > NpcObjectiveRules.MaxEffectDelta
                || effect.EnergyDelta is < NpcObjectiveRules.MinEffectDelta
                or > NpcObjectiveRules.MaxEffectDelta)
                return Result<Needs>.Failure(new Error(
                    "ai.needs_effect_invalid",
                    "Needs effect deltas must be between -100 and 100.",
                    ErrorSeverity.Error));
        }

        var current = _store.Get<Needs>(entity);
        if (current.IsFailure)
            return Result<Needs>.Failure(current.Error!);

        var updated = current.Value;
        foreach (var effect in effects)
        {
            updated = new Needs(
                (int)Math.Clamp(
                    (long)updated.Hunger + effect.HungerDelta, 0, Needs.MaxValue),
                (int)Math.Clamp(
                    (long)updated.Energy + effect.EnergyDelta, 0, Needs.MaxValue));
        }

        if (updated == current.Value)
            return Result<Needs>.Success(updated);
        var stored = _store.Set(entity, updated);
        return stored.IsFailure
            ? Result<Needs>.Failure(stored.Error!)
            : Result<Needs>.Success(updated);
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
