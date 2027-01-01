using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>One objective completed by a pure transition, in logical order.</summary>
public readonly record struct NpcObjectiveCompletion(
    NpcObjective Objective,
    ContentId? HabitId,
    long CompletedAtTick)
{
    public static ContentId? HabitFor(NpcObjective objective)
        => objective.HabitId ?? objective.Kind switch
        {
            NpcObjectiveKind.Eat => ContentId.Parse("npc.habit.eat"),
            NpcObjectiveKind.Rest => ContentId.Parse("npc.habit.rest"),
            _ => null
        };
}

/// <summary>Selector extension point used by the canonical memory-aware planner.</summary>
public delegate Result<NpcObjective?> NpcObjectiveSelector(
    Needs needs,
    NpcObjective? current,
    NpcHabitCatalog catalog);
