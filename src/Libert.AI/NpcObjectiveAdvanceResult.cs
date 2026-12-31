namespace Libert.AI;

/// <summary>
/// A pure logical advance plus the physiological commands completed on its
/// objective boundaries. The commands are ordered and are not applied here.
/// </summary>
public readonly record struct NpcObjectiveAdvanceResult(
    NpcObjectiveState State,
    IReadOnlyList<NpcNeedsEffect> Effects);
