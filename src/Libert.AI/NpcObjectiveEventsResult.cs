namespace Libert.AI;

/// <summary>Pure advance with ordered needs commands and objective completions.</summary>
public readonly record struct NpcObjectiveEventsResult(
    NpcObjectiveState State,
    IReadOnlyList<NpcNeedsEffect> Effects,
    IReadOnlyList<NpcObjectiveCompletion> Completions);
