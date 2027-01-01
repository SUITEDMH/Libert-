using Libert.Core.Results;

namespace Libert.AI;

/// <summary>
/// The single objective transition used by every simulation granularity. It
/// advances directly to objective boundaries while preserving one-tick rules.
/// Failures never expose a partially advanced state.
/// </summary>
public static class NpcObjectiveTransition
{
    private const long CycleDetectionThreshold = 1_000;
    internal const long MaxCommandAdvanceTicks = 1_000_000;

    public static Result<NpcObjectiveState> Advance(
        NpcObjectiveState state, long elapsedTicks, NpcHabitCatalog catalog)
        => AdvanceCore(state, elapsedTicks, catalog, effects: null);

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

    /// <summary>
    /// Advances with ordered completion events. The optional selector and
    /// completion callback are used by the canonical memory-aware runtime; the
    /// callback can update a detached working memory before the next selection.
    /// </summary>
    public static Result<NpcObjectiveEventsResult> AdvanceWithEvents(
        NpcObjectiveState state,
        long elapsedTicks,
        NpcHabitCatalog catalog,
        NpcObjectiveSelector? selector = null,
        Action<NpcObjectiveCompletion>? onCompletion = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var effects = new List<NpcNeedsEffect>();
        var completions = new List<NpcObjectiveCompletion>();
        try
        {
            var advanced = AdvanceWithEffectsCore(
                state, elapsedTicks, catalog, effects, validate: true,
                completions, selector, onCompletion);
            return advanced.IsFailure
                ? Result<NpcObjectiveEventsResult>.Failure(advanced.Error!)
                : Result<NpcObjectiveEventsResult>.Success(
                    new NpcObjectiveEventsResult(
                        advanced.Value, effects.AsReadOnly(), completions.AsReadOnly()));
        }
        catch (Exception exception)
        {
            return Result<NpcObjectiveEventsResult>.Failure(Error.FromException(
                "ai.npc_completion_callback_failed",
                "The objective completion callback failed.",
                ErrorSeverity.Error, exception));
        }
    }

    internal static Result<NpcObjectiveState> AdvanceWithEffects(
        NpcObjectiveState state, long elapsedTicks, NpcHabitCatalog catalog,
        List<NpcNeedsEffect> effects)
        => AdvanceWithEffectsCore(state, elapsedTicks, catalog, effects, validate: false);

    private static Result<NpcObjectiveState> AdvanceWithEffectsCore(
        NpcObjectiveState state,
        long elapsedTicks,
        NpcHabitCatalog catalog,
        List<NpcNeedsEffect> effects,
        bool validate,
        List<NpcObjectiveCompletion>? completions = null,
        NpcObjectiveSelector? selector = null,
        Action<NpcObjectiveCompletion>? onCompletion = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(effects);
        if (elapsedTicks > MaxCommandAdvanceTicks)
            return Result<NpcObjectiveState>.Failure(new Error(
                "ai.npc_command_duration_too_large",
                "A command-emitting advance cannot exceed one million logical ticks.",
                ErrorSeverity.Error));

        var initialEffectCount = effects.Count;
        var initialCompletionCount = completions?.Count ?? 0;
        var advanced = AdvanceCore(
            state, elapsedTicks, catalog, effects, validate,
            completions, selector, onCompletion);
        if (advanced.IsFailure)
        {
            effects.RemoveRange(initialEffectCount, effects.Count - initialEffectCount);
            if (completions is not null)
                completions.RemoveRange(initialCompletionCount, completions.Count - initialCompletionCount);
            return advanced;
        }
        return advanced;
    }

    private static Result<NpcObjectiveState> AdvanceCore(
        NpcObjectiveState state,
        long elapsedTicks,
        NpcHabitCatalog catalog,
        List<NpcNeedsEffect>? effects,
        bool validate = true,
        List<NpcObjectiveCompletion>? completions = null,
        NpcObjectiveSelector? selector = null,
        Action<NpcObjectiveCompletion>? onCompletion = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (elapsedTicks < 0)
            return Result<NpcObjectiveState>.Failure(new Error(
                "ai.npc_duration_negative", "Elapsed NPC time cannot be negative.",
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

            var selected = selector is not null
                ? selector(current.Needs, current.Objective, catalog)
                : validate
                    ? NpcObjectivePlanner.Select(current.Needs, current.Objective, catalog)
                    : NpcObjectivePlanner.SelectValidated(current.Needs, current.Objective, catalog);
            if (selected.IsFailure)
                return Result<NpcObjectiveState>.Failure(selected.Error!);

            if (selected.Value is not { } objective)
                return Result<NpcObjectiveState>.Success(current with { Objective = null });

            if (remainingElapsed < objective.RemainingTicks)
            {
                return Result<NpcObjectiveState>.Success(current with
                {
                    Objective = objective with { RemainingTicks = objective.RemainingTicks - remainingElapsed }
                });
            }

            var segment = objective.RemainingTicks;
            remainingElapsed -= segment;
            consumed = checked(consumed + segment);
            (int HungerDelta, int EnergyDelta) effect;
            if (objective.HabitId is { } id)
            {
                if (!catalog.TryGet(id, out var habit))
                    return Result<NpcObjectiveState>.Failure(new Error(
                        "ai.npc_habit_unknown", $"Objective references unknown habit '{id}'.",
                        ErrorSeverity.Error));
                effect = (habit.HungerDelta, habit.EnergyDelta);
            }
            else
            {
                effect = NpcObjectiveRules.NeedsEffect(objective.Kind);
            }

            var completion = new NpcObjectiveCompletion(
                objective, NpcObjectiveCompletion.HabitFor(objective), consumed);
            completions?.Add(completion);
            onCompletion?.Invoke(completion);
            effects?.Add(new NpcNeedsEffect(effect.HungerDelta, effect.EnergyDelta));
            var needs = ApplyEffect(current.Needs, effect);
            var next = selector is not null
                ? selector(needs, null, catalog)
                : validate
                    ? NpcObjectivePlanner.Select(needs, null, catalog)
                    : NpcObjectivePlanner.SelectValidated(needs, null, catalog);
            if (next.IsFailure)
                return Result<NpcObjectiveState>.Failure(next.Error!);
            current = new NpcObjectiveState(needs, next.Value);
            if (remainingElapsed == 0)
                return Result<NpcObjectiveState>.Success(current);
        }
    }

    private static Needs ApplyEffect(
        Needs needs, (int HungerDelta, int EnergyDelta) effect)
        => new(
            (int)Math.Clamp((long)needs.Hunger + effect.HungerDelta, 0, Needs.MaxValue),
            (int)Math.Clamp((long)needs.Energy + effect.EnergyDelta, 0, Needs.MaxValue));
}
