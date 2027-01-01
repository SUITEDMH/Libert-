using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// Adapts pure NPC objectives to the engine scheduler. Legacy objective entities
/// keep their level-based cadence. Entities carrying <see cref="NpcCanonicalSimulation"/>
/// use the canonical 60 Hz path, own their physiological decay, and persist memory.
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
        var focusPoint = Interest.FocusPoint(
            _store, _focusProvider?.Invoke() ?? _focus);
        var canonicalIds = _store.With<NpcCanonicalSimulation>().ToHashSet();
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
                continue;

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

            if (canonicalIds.Contains(id))
            {
                var canonical = ExecuteCanonical(
                    id, runtime, needsRead.Value, level, context);
                if (canonical.IsFailure)
                    return SystemExecutionResult.Failed(canonical.Error!);
                continue;
            }

            var batch = NpcSimulationCadence.For(level);
            var converted = NpcSimulationTimeAdapter.Convert(
                context.Delta, runtime.EngineRemainder);
            if (converted.IsFailure)
                return SystemExecutionResult.Failed(converted.Error!);

            var available = (Int128)runtime.PendingTicks + converted.Value.LogicalTicks;
            if (available > long.MaxValue)
                return SystemExecutionResult.Failed(new Error(
                    "ai.npc_runtime_time_overflow", "The pending NPC duration is too large.",
                    ErrorSeverity.Error));
            var completeBatches = (long)(available / (Int128)batch);
            var consumed = completeBatches * batch;
            if (consumed > NpcObjectiveTransition.MaxCommandAdvanceTicks)
                return SystemExecutionResult.Failed(new Error(
                    "ai.npc_runtime_duration_too_large",
                    "One runtime run cannot emit more than one million logical ticks of commands.",
                    ErrorSeverity.Error));
            var pending = (long)(available - consumed);
            var shadow = new NpcObjectiveState(needsRead.Value, runtime.Objective);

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
            if (updated != runtime)
            {
                var stored = _store.Set(id, updated);
                if (stored.IsFailure)
                    return SystemExecutionResult.Failed(stored.Error!);
            }
        }
        return SystemExecutionResult.Completed();
    }

    /// <summary>
    /// Builds complete canonical seconds in a detached state, then applies their
    /// ordered commands in one owner call. NeedsSystem skips these entities, so
    /// the decay in this method is the only physiological decay for them.
    /// </summary>
    private Result ExecuteCanonical(
        EntityId id,
        NpcObjectiveRuntimeState runtime,
        Needs needs,
        NpcSimulationLevel level,
        in SimulationStepContext context)
    {
        var clockRead = _store.Get<NpcCanonicalSimulation>(id);
        if (clockRead.IsFailure)
            return Result.Failure(clockRead.Error!);
        var clock = clockRead.Value;
        if (clock.LogicalTicks < 0)
            return Failure("ai.npc_canonical_clock_invalid", "The canonical NPC clock is invalid.");
        var memoryRead = _store.Get<NpcMemory>(id);
        if (memoryRead.IsFailure)
            return Result.Failure(memoryRead.Error!);
        var memory = memoryRead.Value;
        var memoryValid = memory.Validate();
        if (memoryValid.IsFailure)
            return Result.Failure(memoryValid.Error!);

        var converted = NpcSimulationTimeAdapter.Convert(
            context.Delta, runtime.EngineRemainder);
        if (converted.IsFailure)
            return Result.Failure(converted.Error!);
        var available = (Int128)runtime.PendingTicks + converted.Value.LogicalTicks;
        if (available > long.MaxValue)
            return Failure("ai.npc_runtime_time_overflow", "The pending NPC duration is too large.");
        var completeSeconds = (long)(available / NpcSimulationCadence.TicksPerSecond);
        var consumed = completeSeconds * NpcSimulationCadence.TicksPerSecond;
        if (consumed > NpcObjectiveTransition.MaxCommandAdvanceTicks)
            return Failure("ai.npc_runtime_duration_too_large",
                "One canonical run cannot exceed one million logical ticks.");
        var pending = (long)(available - consumed);

        if (consumed == 0)
        {
            var waiting = runtime with
            {
                Level = level,
                PendingTicks = pending,
                EngineRemainder = converted.Value.Remainder
            };
            return waiting == runtime ? Result.Success() : _store.Set(id, waiting);
        }
        if (clock.LogicalTicks > long.MaxValue - consumed)
            return Failure("ai.npc_canonical_clock_overflow", "The canonical NPC clock overflowed.");

        var commands = new List<NpcNeedsEffect>();
        var shadow = new NpcObjectiveState(needs, runtime.Objective);
        var workingMemory = memory;
        var workingClock = clock.LogicalTicks;
        var memoryChanged = false;
        Error? callbackError = null;

        for (var second = 0; second < completeSeconds; second++)
        {
            var secondStart = workingClock;
            var decayed = NeedsSystem.ApplyDecay(shadow.Needs);
            Func<ContentId, int> relationBonus = habitId =>
                _catalog.TryGet(habitId, out var habit)
                    ? NpcRelationBonus.Calculate(_store, id, habit)
                    : 0;
            var advanced = NpcObjectiveTransition.AdvanceWithEvents(
                shadow with { Needs = decayed },
                NpcSimulationCadence.TicksPerSecond,
                _catalog,
                selector: (currentNeeds, currentObjective, catalog) =>
                    NpcCanonicalPlanner.Select(
                        currentNeeds, currentObjective, catalog, workingMemory,
                        secondStart, relationBonus),
                onCompletion: completion =>
                {
                    if (completion.HabitId is not { } habitId)
                        return;
                    try
                    {
                        var recordedAt = checked(secondStart + completion.CompletedAtTick);
                        var appended = workingMemory.Append(habitId, recordedAt);
                        if (appended.IsFailure)
                        {
                            callbackError = appended.Error;
                            return;
                        }
                        workingMemory = appended.Value;
                        memoryChanged = true;
                    }
                    catch (OverflowException)
                    {
                        callbackError = new Error(
                            "ai.npc_memory_time_overflow", "The memory completion time overflowed.",
                            ErrorSeverity.Error);
                    }
                });
            if (advanced.IsFailure)
                return Result.Failure(advanced.Error!);
            if (callbackError is not null)
                return Result.Failure(callbackError);
            shadow = advanced.Value.State;
            // Decay precedes every objective effect of this canonical second.
            commands.Add(new NpcNeedsEffect(
                NeedsSystem.HungerPerRun, -NeedsSystem.EnergyPerRun));
            commands.AddRange(advanced.Value.Effects);
            workingClock = checked(secondStart + NpcSimulationCadence.TicksPerSecond);
        }

        var applied = _needsOwner.ApplyCommands(id, commands.ToArray());
        if (applied.IsFailure)
            return Result.Failure(applied.Error!);
        var ownerRead = _store.Get<Needs>(id);
        if (ownerRead.IsFailure || applied.Value != shadow.Needs
            || ownerRead.Value != applied.Value)
            return Failure("ai.npc_needs_owner_mismatch",
                "The needs owner did not apply the canonical commands exactly.");

        if (memoryChanged)
        {
            var storedMemory = _store.Set(id, workingMemory);
            if (storedMemory.IsFailure)
                return Result.Failure(storedMemory.Error!);
        }
        var updatedClock = clock with { LogicalTicks = workingClock };
        if (updatedClock != clock)
        {
            var storedClock = _store.Set(id, updatedClock);
            if (storedClock.IsFailure)
                return Result.Failure(storedClock.Error!);
        }
        var updatedRuntime = runtime with
        {
            Level = level,
            Objective = shadow.Objective,
            PendingTicks = pending,
            EngineRemainder = converted.Value.Remainder
        };
        return updatedRuntime == runtime ? Result.Success() : _store.Set(id, updatedRuntime);
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
        => ValueTask.FromResult(Result.Success());
}
