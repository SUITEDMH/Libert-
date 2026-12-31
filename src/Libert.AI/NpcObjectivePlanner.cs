using Libert.Core.Results;

namespace Libert.AI;

/// <summary>Deterministic objective selection shared by every tick.</summary>
public static class NpcObjectivePlanner
{
    /// <summary>
    /// Selects or continues an objective. Needs are re-evaluated on every
    /// tick: energy wins over hunger, and an active habit is interrupted by
    /// either needs objective. Without a needs objective, an active habit
    /// continues; otherwise the first catalogue entry is selected.
    /// </summary>
    public static Result<NpcObjective?> Select(
        Needs needs, NpcObjective? current, NpcHabitCatalog catalog)
        => SelectCore(needs, current, catalog, validate: true);

    /// <summary>Selects after the runtime caller has validated needs and the
    /// current objective. The catalogue owns validated habit definitions.</summary>
    internal static Result<NpcObjective?> SelectValidated(
        Needs needs, NpcObjective? current, NpcHabitCatalog catalog)
        => SelectCore(needs, current, catalog, validate: false);

    private static Result<NpcObjective?> SelectCore(
        Needs needs, NpcObjective? current, NpcHabitCatalog catalog, bool validate)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (validate)
        {
            var validNeeds = NpcObjectiveRules.ValidateNeeds(needs);
            if (validNeeds.IsFailure)
                return Result<NpcObjective?>.Failure(validNeeds.Error!);
            var validCurrent = ValidateCurrent(current, catalog);
            if (validCurrent.IsFailure)
                return Result<NpcObjective?>.Failure(validCurrent.Error!);
        }

        var priority = NpcObjectiveRules.PriorityKind(needs);
        if (priority is { } kind)
        {
            if (current is { } active
                && active.HabitId is null
                && active.Kind == kind)
                return Result<NpcObjective?>.Success(active);
            return Result<NpcObjective?>.Success(
                NpcObjectiveRules.NeedsObjective(kind));
        }

        if (current is { HabitId: not null } habit)
            return Result<NpcObjective?>.Success(habit);

        if (catalog.First is { } first)
            return Result<NpcObjective?>.Success(FromHabit(first));
        return Result<NpcObjective?>.Success(null);
    }

    public static NpcObjective FromHabit(NpcHabit habit)
        => new(
            habit.Kind, habit.Id, habit.Target,
            habit.DurationTicks, habit.DurationTicks);

    internal static Result ValidateCurrent(
        NpcObjective? current, NpcHabitCatalog catalog,
        bool validateObjective = true)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (current is not { } existing)
            return Result.Success();

        if (validateObjective)
        {
            var validObjective = NpcObjectiveRules.ValidateObjective(existing);
            if (validObjective.IsFailure)
                return validObjective;
        }
        if (existing.HabitId is not { } id)
            return Result.Success();
        if (!catalog.TryGet(id, out var definition))
            return Result.Failure(new Error(
                "ai.npc_habit_unknown",
                $"Objective references unknown habit '{id}'.",
                ErrorSeverity.Error));
        if (!Matches(definition, existing))
            return Result.Failure(new Error(
                "ai.npc_habit_mismatch",
                $"Objective '{id}' does not match its catalogue definition.",
                ErrorSeverity.Error));
        return Result.Success();
    }

    private static bool Matches(NpcHabit definition, NpcObjective objective)
        => definition.Kind == objective.Kind
            && definition.DurationTicks == objective.DurationTicks
            && definition.Target == objective.Target;
}
