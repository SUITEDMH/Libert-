using Libert.Core.Results;

namespace Libert.AI;

/// <summary>
/// The single objective transition used by detailed, intermediate and
/// aggregated advances. It advances directly to the next objective boundary
/// while preserving the same rules as one-tick transitions. Failures never
/// expose a partially advanced state.
/// </summary>
public static class NpcObjectiveTransition
{
    private const long CycleDetectionThreshold = 1_000;

    /// <summary>
    /// Upper bound for advances that must materialize every physiological
    /// command. State-only advances keep their cycle optimization and are not
    /// subject to this resource bound.
    /// </summary>
    internal const long MaxCommandAdvanceTicks = 1_000_000;

    public static Result<NpcObjectiveState> Advance(
        NpcObjectiveState state, long elapsedTicks, NpcHabitCatalog catalog)
        => AdvanceCore(state, elapsedTicks, catalog, effects: null);

    /// <summary>
    /// Advances the same pure transition and exposes every completed objective
    /// effect in logical order. The caller remains responsible for sending those
    /// effects to the owner of <see cref="Needs"/>.
    /// <remarks>Durations above <see cref="MaxCommandAdvanceTicks"/> are refused
    /// because every command must be materialized; state-only advances do not
    /// have this bound.</remarks>
    /// </summary>
    public static Result<NpcObjectiveAdvanceResult> AdvanceWithEffects(
        NpcObjectiveState state, long elapsedTicks, NpcHabitCatalog catalog)
    {
        var effects = new List<NpcNeedsEffect>();
        var advanced = AdvanceWithEffectsCore(
            state, elapsedTicks, catalog, effects, validate: true);
        return advanced.IsFailure
            ? Result<NpcObjectiveAdvanceResult>.Failure(advanced.Error!)
            : Result<NpcObjectiveAdvanceResult>.Success(
                new NpcObjectiveAdvanceResult(advanced.Value, effects.AsReadOnly()));
    }

    /// <summary>Internal allocation-conscious path for the runtime system.
    /// The caller has already validated the state and catalogue reference.
    /// Effects are appended to a caller-owned buffer and rolled back on failure;
    /// the public API above keeps its independent read-only result.</summary>
    internal static Result<NpcObjectiveState> AdvanceWithEffects(
        NpcObjectiveState state, long elapsedTicks, NpcHabitCatalog catalog,
        List<NpcNeedsEffect> effects)
        => AdvanceWithEffectsCore(
            state, elapsedTicks, catalog, effects, validate: false);

    private static Result<NpcObjectiveState> AdvanceWithEffectsCore(
        NpcObjectiveState state, long elapsedTicks, NpcHabitCatalog catalog,
        List<NpcNeedsEffect> effects, bool validate)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(effects);
        if (elapsedTicks > MaxCommandAdvanceTicks)
            return Result<NpcObjectiveState>.Failure(new Error(
                "ai.npc_command_duration_too_large",
                "A command-emitting advance cannot exceed one million logical ticks.",
                ErrorSeverity.Error));

        var initialCount = effects.Count;
        var advanced = AdvanceCore(state, elapsedTicks, catalog, effects, validate);
        if (advanced.IsFailure)
        {
            effects.RemoveRange(initialCount, effects.Count - initialCount);
            return Result<NpcObjectiveState>.Failure(advanced.Error!);
        }
        return advanced;
    }

    private static Result<NpcObjectiveState> AdvanceCore(
        NpcObjectiveState state, long elapsedTicks, NpcHabitCatalog catalog,
        List<NpcNeedsEffect>? effects, bool validate = true)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (elapsedTicks < 0)
            return Result<NpcObjectiveState>.Failure(new Error(
                "ai.npc_duration_negative",
                "Elapsed NPC time cannot be negative.",
                ErrorSeverity.Error));

        if (validate)
        {
            var validState = NpcObjectiveRules.ValidateState(state);
            if (validState.IsFailure)
                return Result<NpcObjectiveState>.Failure(validState.Error!);
            var validCurrent = NpcObjectivePlanner.ValidateCurrent(
                state.Objective, catalog, validateObjective: false);
            if (validCurrent.IsFailure)
                return Result<NpcObjectiveState>.Failure(validCurrent.Error!);
        }
        if (elapsedTicks == 0)
            return Result<NpcObjectiveState>.Success(state);

        var current = state;
        var remainingElapsed = elapsedTicks;
        long consumed = 0;
        // Skipping a repeated cycle is valid for a state-only advance. When
        // commands are requested, every effect must remain observable, so the
        // optimization is deliberately disabled on that path.
        Dictionary<NpcObjectiveState, long>? seen = effects is null
            && elapsedTicks > CycleDetectionThreshold
            ? new Dictionary<NpcObjectiveState, long>()
            : null;

        while (true)
        {
            if (seen is not null)
            {
                if (seen.TryGetValue(current, out var previousConsumed))
                {
                    var cycleDuration = consumed - previousConsumed;
                    if (cycleDuration > 0 && remainingElapsed >= cycleDuration)
                    {
                        // The complete logical state repeats. Skip whole
                        // cycles instead of iterating once per objective.
                        remainingElapsed %= cycleDuration;
                        seen.Clear();
                        consumed = 0;
                        if (remainingElapsed == 0)
                            return Result<NpcObjectiveState>.Success(current);
                        continue;
                    }
                }
                else
                {
                    seen.Add(current, consumed);
                }
            }

            var selected = validate
                ? NpcObjectivePlanner.Select(
                    current.Needs, current.Objective, catalog)
                : NpcObjectivePlanner.SelectValidated(
                    current.Needs, current.Objective, catalog);
            if (selected.IsFailure)
                return Result<NpcObjectiveState>.Failure(selected.Error!);

            if (selected.Value is not { } objective)
            {
                // An empty catalogue with no needs objective has no work to
                // do, but the requested logical time still passes.
                return Result<NpcObjectiveState>.Success(
                    current with { Objective = null });
            }

            if (remainingElapsed < objective.RemainingTicks)
            {
                return Result<NpcObjectiveState>.Success(current with
                {
                    Objective = objective with
                    {
                        RemainingTicks = objective.RemainingTicks - remainingElapsed
                    }
                });
            }

            // Complete the objective at the end of this segment. The next
            // objective starts on the following tick, exactly as in the
            // one-tick reference transition.
            var segment = objective.RemainingTicks;
            remainingElapsed -= segment;
            consumed = checked(consumed + segment);
            (int HungerDelta, int EnergyDelta) effect;
            if (objective.HabitId is { } id)
            {
                if (!catalog.TryGet(id, out var habit))
                    return Result<NpcObjectiveState>.Failure(new Error(
                        "ai.npc_habit_unknown",
                        $"Objective references unknown habit '{id}'.",
                        ErrorSeverity.Error));
                effect = (habit.HungerDelta, habit.EnergyDelta);
            }
            else
            {
                effect = NpcObjectiveRules.NeedsEffect(objective.Kind);
            }

            effects?.Add(new NpcNeedsEffect(effect.HungerDelta, effect.EnergyDelta));
            var needs = ApplyEffect(current.Needs, effect);
            var next = NpcObjectivePlanner.Select(needs, null, catalog);
            if (next.IsFailure)
                return Result<NpcObjectiveState>.Failure(next.Error!);
            current = new NpcObjectiveState(needs, next.Value);
            if (remainingElapsed == 0)
                return Result<NpcObjectiveState>.Success(current);
        }
    }

    // Pure logical projection only: no EntityStore or existing Needs
    // component is written by this vertical slice.
    private static Needs ApplyEffect(
        Needs needs, (int HungerDelta, int EnergyDelta) effect)
        => new(
            (int)Math.Clamp(
                (long)needs.Hunger + effect.HungerDelta, 0, Needs.MaxValue),
            (int)Math.Clamp(
                (long)needs.Energy + effect.EnergyDelta, 0, Needs.MaxValue));
}
