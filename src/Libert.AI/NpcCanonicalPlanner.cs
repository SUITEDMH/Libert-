using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>Memory- and relation-aware selection for the canonical 60 Hz path.</summary>
public static class NpcCanonicalPlanner
{
    public static Result<NpcObjective?> Select(
        Needs needs,
        NpcObjective? current,
        NpcHabitCatalog catalog,
        NpcMemory memory,
        long nowTicks,
        Func<ContentId, int>? relationBonus = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var validNeeds = NpcObjectiveRules.ValidateNeeds(needs);
        if (validNeeds.IsFailure)
            return Result<NpcObjective?>.Failure(validNeeds.Error!);
        var validCurrent = NpcObjectivePlanner.ValidateCurrent(current, catalog);
        if (validCurrent.IsFailure)
            return Result<NpcObjective?>.Failure(validCurrent.Error!);
        var validMemory = memory.Validate();
        if (validMemory.IsFailure)
            return Result<NpcObjective?>.Failure(validMemory.Error!);

        var priority = NpcObjectiveRules.PriorityKind(needs);
        if (priority is { } kind)
        {
            if (current is { } active && active.HabitId is null && active.Kind == kind)
                return Result<NpcObjective?>.Success(active);
            return Result<NpcObjective?>.Success(NpcObjectiveRules.NeedsObjective(kind));
        }

        if (current is { HabitId: not null } habit)
            return Result<NpcObjective?>.Success(habit);

        var ranked = NpcMemoryRanking.Rank(memory, catalog, nowTicks, relationBonus);
        if (ranked.Count > 0 && catalog.TryGet(ranked[0].HabitId, out var selected))
            return Result<NpcObjective?>.Success(NpcObjectivePlanner.FromHabit(selected));
        return Result<NpcObjective?>.Success(null);
    }
}
