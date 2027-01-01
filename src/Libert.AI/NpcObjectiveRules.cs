using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>Shared thresholds, defaults and validation for NPC objectives.</summary>
public static class NpcObjectiveRules
{
    public const int HungerThreshold = 70;
    public const int EnergyThreshold = 30;
    public const int MinEffectDelta = -Needs.MaxValue;
    public const int MaxEffectDelta = Needs.MaxValue;

    public const int EatHungerDelta = -50;
    public const int RestEnergyDelta = 50;

    public static Result ValidateNeeds(Needs needs)
        => needs.Hunger is < 0 or > Needs.MaxValue
            || needs.Energy is < 0 or > Needs.MaxValue
            ? Invalid("ai.npc_needs_invalid", "Needs must be between 0 and 100.")
            : Result.Success();

    public static Result ValidateHabit(NpcHabit habit)
    {
        // ContentId values are created only by Parse/TryParse; default(ContentId)
        // is the sole invalid typed value. Raw JSON is parsed before this check.
        if (string.IsNullOrEmpty(habit.Id.Value))
            return Invalid("ai.npc_habit_id_invalid", "A habit requires a valid ContentId.");
        if (!Enum.IsDefined(habit.Kind))
            return Invalid("ai.npc_habit_kind_invalid", "The habit objective kind is invalid.");
        if (habit.DurationTicks <= 0)
            return Invalid("ai.npc_habit_duration_invalid", "A habit duration must be positive.");
        if (habit.HungerDelta is < MinEffectDelta or > MaxEffectDelta
            || habit.EnergyDelta is < MinEffectDelta or > MaxEffectDelta)
            return Invalid(
                "ai.npc_habit_effect_invalid",
                "Habit effects must be between -100 and 100.");
        if (habit.RelationWeight is < 0 or > 100
            || habit.RelationKind is not null && habit.RelationTarget is null
            || habit.RelationWeight != 100 && habit.RelationTarget is null)
            return Invalid(
                "ai.npc_habit_relation_invalid",
                "A relation bonus needs a target and a weight between 0 and 100.");
        return Result.Success();
    }

    public static Result ValidateObjective(NpcObjective objective)
    {
        if (!Enum.IsDefined(objective.Kind))
            return Invalid("ai.npc_objective_kind_invalid", "The objective kind is invalid.");
        if (objective.DurationTicks <= 0)
            return Invalid(
                "ai.npc_objective_duration_invalid", "An objective duration must be positive.");
        if (objective.RemainingTicks <= 0
            || objective.RemainingTicks > objective.DurationTicks)
            return Invalid(
                "ai.npc_objective_remaining_invalid",
                "Remaining time must be positive and no greater than the duration.");

        if (objective.HabitId is not { } habitId)
        {
            if (objective.Target is not null || objective.Kind == NpcObjectiveKind.Wander)
                return Invalid(
                    "ai.npc_objective_needs_invalid",
                    "A needs-driven objective has no habit id or target and is eat or rest.");
            return Result.Success();
        }

        if (string.IsNullOrEmpty(habitId.Value))
            return Invalid("ai.npc_objective_habit_invalid", "The habit ContentId is invalid.");
        return Result.Success();
    }

    public static Result ValidateState(NpcObjectiveState state)
    {
        var needs = ValidateNeeds(state.Needs);
        if (needs.IsFailure)
            return needs;
        return state.Objective is { } objective
            ? ValidateObjective(objective)
            : Result.Success();
    }

    /// <summary>Energy has priority when both need thresholds are active.</summary>
    public static NpcObjectiveKind? PriorityKind(Needs needs)
    {
        if (needs.Energy <= EnergyThreshold)
            return NpcObjectiveKind.Rest;
        if (needs.Hunger >= HungerThreshold)
            return NpcObjectiveKind.Eat;
        return null;
    }

    public static NpcObjective NeedsObjective(NpcObjectiveKind kind)
    {
        if (kind is not (NpcObjectiveKind.Eat or NpcObjectiveKind.Rest))
            throw new ArgumentOutOfRangeException(
                nameof(kind), "Only eat and rest are needs-driven objectives.");
        return new NpcObjective(
            kind, HabitId: null, Target: null,
            NpcObjective.NeedsDurationTicks, NpcObjective.NeedsDurationTicks);
    }

    public static (int HungerDelta, int EnergyDelta) NeedsEffect(NpcObjectiveKind kind)
        => kind switch
        {
            NpcObjectiveKind.Eat => (EatHungerDelta, 0),
            NpcObjectiveKind.Rest => (0, RestEnergyDelta),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

    private static Result Invalid(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
