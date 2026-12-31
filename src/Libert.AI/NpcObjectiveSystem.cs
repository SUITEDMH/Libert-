using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// Adapts the pure 60 Hz objective clock to the engine scheduler. The component
/// is an explicit opt-in; entities without it are not given objectives. Needs
/// remain owned by <see cref="INpcNeedsCommandOwner"/>: this system only sends
/// ordered effects and stores the objective/time component.
/// </summary>
public sealed class NpcObjectiveSystem : ISimulationSystem
{
    private readonly EntityStore _store;
    private readonly INpcNeedsCommandOwner _needsOwner;
    private readonly NpcHabitCatalog _catalog;
    private readonly EntityId? _focus;
    private readonly Func<EntityId?>? _focusProvider;
    private readonly Func<WorldPosition, WorldPosition, long, NpcSimulationLevel>? _levelProvider;
    private readonly long _radiusCells;

    public NpcObjectiveSystem(
        EntityStore store, INpcNeedsCommandOwner needsOwner,
        NpcHabitCatalog? catalog = null,
        EntityId? focus = null, long radiusCells = long.MaxValue,
        Func<EntityId?>? focusProvider = null,
        Func<WorldPosition, WorldPosition, long, NpcSimulationLevel>? levelProvider = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(needsOwner);
        if (focus is not null && focusProvider is not null)
            throw new ArgumentException(
                "Choose either a fixed focus or a focus provider, not both.",
                nameof(focusProvider));

        _store = store;
        _needsOwner = needsOwner;
        _catalog = catalog ?? NpcHabitCatalog.Default;
        _focus = focus;
        _focusProvider = focusProvider;
        _levelProvider = levelProvider;
        _radiusCells = radiusCells;
    }

    public SystemDescriptor Descriptor { get; } = new(
        ContentId.Parse("ai.npc_objectives"),
        contractVersion: 1,
        SimulationPhase.ScheduledSystems,
        SystemPriority.Low,
        interval: SimulationDuration.Zero,
        allowMissingFromLegacyCapture: true);

    public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());

    public SystemExecutionResult Execute(in SimulationStepContext context)
    {
        // Read the focus once, just as WanderSystem does. An absent or
        // unreadable focus fails open; a missing NPC location also fails open
        // because there is no evidence that the NPC is outside projection.
        var focusPoint = Interest.FocusPoint(
            _store, _focusProvider?.Invoke() ?? _focus);
        var commands = new List<NpcNeedsEffect>();

        foreach (var id in _store.With<NpcObjectiveRuntimeState>())
        {
            commands.Clear();
            var runtimeRead = _store.Get<NpcObjectiveRuntimeState>(id);
            if (runtimeRead.IsFailure)
                return SystemExecutionResult.Failed(runtimeRead.Error!);
            var runtime = runtimeRead.Value;
            var locationRead = _store.Get<Location>(id);
            var position = locationRead.IsSuccess
                ? locationRead.Value.Position
                : (WorldPosition?)null;
            var projected = position is null || focusPoint is null
                || Interest.IsNear(focusPoint.Value, position.Value, _radiusCells);
            if (!projected)
            {
                // In particular, do not even consume the engine delta into the
                // component remainder. The frozen interval cannot become a
                // later catch-up obligation.
                continue;
            }

            // A frozen entity is skipped before validating or reading Needs.
            // Thus a broken or missing physiological component cannot turn a
            // freeze into a mutation or a system failure.
            var valid = NpcObjectiveRuntimeStateRules.Validate(runtime);
            if (valid.IsFailure)
                return SystemExecutionResult.Failed(valid.Error!);
            valid = NpcObjectivePlanner.ValidateCurrent(
                runtime.Objective, _catalog, validateObjective: false);
            if (valid.IsFailure)
                return SystemExecutionResult.Failed(valid.Error!);

            var needsRead = _store.Get<Needs>(id);
            if (needsRead.IsFailure)
                return SystemExecutionResult.Failed(needsRead.Error!);
            valid = NpcObjectiveRules.ValidateNeeds(needsRead.Value);
            if (valid.IsFailure)
                return SystemExecutionResult.Failed(valid.Error!);

            var level = runtime.Level;
            if (_levelProvider is not null && focusPoint is not null && position is not null)
            {
                level = _levelProvider(focusPoint.Value, position.Value, _radiusCells);
                if (!Enum.IsDefined(level))
                    return SystemExecutionResult.Failed(new Error(
                        "ai.npc_simulation_level_invalid",
                        "The NPC simulation level provider returned an invalid level.",
                        ErrorSeverity.Error));
            }
            var batch = NpcSimulationCadence.For(level);
            var converted = NpcSimulationTimeAdapter.Convert(
                context.Delta, runtime.EngineRemainder);
            if (converted.IsFailure)
                return SystemExecutionResult.Failed(converted.Error!);

            var available = (Int128)runtime.PendingTicks
                + converted.Value.LogicalTicks;
            if (available > long.MaxValue)
                return SystemExecutionResult.Failed(new Error(
                    "ai.npc_runtime_time_overflow",
                    "The pending NPC duration is too large.", ErrorSeverity.Error));

            var completeBatches = (long)(available / (Int128)batch);
            var consumed = completeBatches * batch;
            if (consumed > NpcObjectiveTransition.MaxCommandAdvanceTicks)
                return SystemExecutionResult.Failed(new Error(
                    "ai.npc_runtime_duration_too_large",
                    "One runtime run cannot emit more than one million logical ticks of commands.",
                    ErrorSeverity.Error));
            var pending = (long)(available - consumed);
            var shadow = new NpcObjectiveState(needsRead.Value, runtime.Objective);

            // The pure transition accepts the whole due duration and emits the
            // same ordered effects as repeated batch advances. One call avoids
            // repeating validation and buffer setup for every completed batch.
            if (completeBatches > 0)
            {
                var advanced = NpcObjectiveTransition.AdvanceWithEffects(
                    shadow, consumed, _catalog, commands);
                if (advanced.IsFailure)
                    return SystemExecutionResult.Failed(advanced.Error!);
                shadow = advanced.Value;
            }

            if (commands.Count > 0)
            {
                // The owner receives a stable snapshot; the reusable buffer can
                // then be cleared for the next entity without changing the batch.
                var applied = _needsOwner.ApplyCommands(id, commands.ToArray());
                if (applied.IsFailure)
                    return SystemExecutionResult.Failed(applied.Error!);
                var ownerRead = _store.Get<Needs>(id);
                if (ownerRead.IsFailure || applied.Value != shadow.Needs
                    || ownerRead.Value != applied.Value)
                    return SystemExecutionResult.Failed(new Error(
                        "ai.npc_needs_owner_mismatch",
                        "The needs owner did not apply the objective commands exactly.",
                        ErrorSeverity.Error));
            }

            var updated = runtime with
            {
                Level = level,
                Objective = shadow.Objective,
                PendingTicks = pending,
                EngineRemainder = converted.Value.Remainder
            };
            // The input runtime, level, time remainder and objective were
            // validated above; a successful pure transition preserves those
            // invariants, so the updated component needs no second validation.
            if (updated != runtime)
            {
                var stored = _store.Set(id, updated);
                if (stored.IsFailure)
                    return SystemExecutionResult.Failed(stored.Error!);
            }
        }

        return SystemExecutionResult.Completed();
    }

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
