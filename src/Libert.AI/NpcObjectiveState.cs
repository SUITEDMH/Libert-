namespace Libert.AI;

/// <summary>
/// Logical state compared between simulation levels. Needs are included so
/// objective effects cannot make two levels diverge silently. This is a pure
/// DTO, not an EntityStore component or a SessionCodecs registration.
/// </summary>
public readonly record struct NpcObjectiveState(
    Needs Needs,
    NpcObjective? Objective)
{
    public static NpcObjectiveState Initial(Needs needs)
        => new(needs, Objective: null);
}
