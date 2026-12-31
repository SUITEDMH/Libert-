using Libert.Core.Entities;
using Libert.Core.Results;

namespace Libert.AI;

/// <summary>
/// Runtime objective state stored on an NPC entity. Needs stay in their own
/// component; this state owns only the objective, its level and the exact
/// time fractions needed to resume without catch-up.
/// </summary>
public readonly record struct NpcObjectiveRuntimeState(
    NpcObjective? Objective,
    NpcSimulationLevel Level,
    long PendingTicks,
    long EngineRemainder) : IEntityComponent
{
    public static NpcObjectiveRuntimeState Create(
        NpcSimulationLevel level, NpcObjective? objective = null)
        => new(objective, level, PendingTicks: 0, EngineRemainder: 0);
}

/// <summary>Validation shared by the runtime system and its session codec.</summary>
public static class NpcObjectiveRuntimeStateRules
{
    public static Result Validate(NpcObjectiveRuntimeState state)
    {
        if (!Enum.IsDefined(typeof(NpcSimulationLevel), state.Level))
            return Invalid("ai.npc_runtime_level_invalid", "The NPC simulation level is invalid.");

        // Pending time can temporarily exceed a batch when the composition
        // changes the stored level. The runtime consumes complete batches
        // before storing a new remainder; it is never a negative or fractional
        // value.
        if (state.PendingTicks < 0)
            return Invalid(
                "ai.npc_runtime_pending_invalid",
                "Pending NPC time must be non-negative.");
        if (state.EngineRemainder < 0
            || state.EngineRemainder >= TimeSpan.TicksPerSecond)
            return Invalid(
                "ai.npc_runtime_remainder_invalid", "The engine time remainder is invalid.");

        return state.Objective is { } objective
            ? NpcObjectiveRules.ValidateObjective(objective)
            : Result.Success();
    }

    private static Result Invalid(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
