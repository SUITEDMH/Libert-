using Libert.Core.Results;
using Libert.World;

namespace Libert.AI;

/// <summary>
/// Entry points for the three pure simulation granularities. Each call is
/// one due batch; callers schedule the next batch, so no hidden accumulator
/// or catch-up can appear after a frozen call.
/// </summary>
public static class NpcSimulationLevels
{
    public static Result<NpcSimulationResult> Detailed(
        NpcObjectiveState state, NpcHabitCatalog catalog, bool isProjected = true)
        => Advance(state, NpcSimulationLevel.Detailed, catalog, isProjected);

    public static Result<NpcSimulationResult> Intermediate(
        NpcObjectiveState state, NpcHabitCatalog catalog, bool isProjected = true)
        => Advance(state, NpcSimulationLevel.Intermediate, catalog, isProjected);

    public static Result<NpcSimulationResult> Aggregated(
        NpcObjectiveState state, NpcHabitCatalog catalog, bool isProjected = true)
        => Advance(state, NpcSimulationLevel.Aggregated, catalog, isProjected);

    /// <summary>Advances exactly one due batch of the requested level.</summary>
    public static Result<NpcSimulationResult> Advance(
        NpcObjectiveState state,
        NpcSimulationLevel level,
        NpcHabitCatalog catalog,
        bool isProjected = true)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!Enum.IsDefined(typeof(NpcSimulationLevel), level))
            return Failure("ai.npc_simulation_level_invalid", "The simulation level is invalid.");

        if (!isProjected)
            return Result<NpcSimulationResult>.Success(
                new NpcSimulationResult(state, ConsumedTicks: 0, IsFrozen: true));

        var elapsed = NpcSimulationCadence.For(level);
        var advanced = NpcObjectiveTransition.Advance(state, elapsed, catalog);
        if (advanced.IsFailure)
            return Result<NpcSimulationResult>.Failure(advanced.Error!);
        return Result<NpcSimulationResult>.Success(
            new NpcSimulationResult(advanced.Value, elapsed, IsFrozen: false));
    }

    /// <summary>
    /// Applies the existing Interest freeze rule before advancing. With no
    /// focus, Interest fails open and the NPC remains projected.
    /// </summary>
    public static Result<NpcSimulationResult> AdvanceWithProjection(
        NpcObjectiveState state,
        NpcSimulationLevel level,
        NpcHabitCatalog catalog,
        WorldPosition? focus,
        WorldPosition position,
        long radiusCells)
    {
        var projected = focus is null || Interest.IsNear(focus.Value, position, radiusCells);
        return Advance(state, level, catalog, projected);
    }

    private static Result<NpcSimulationResult> Failure(string code, string message)
        => Result<NpcSimulationResult>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
