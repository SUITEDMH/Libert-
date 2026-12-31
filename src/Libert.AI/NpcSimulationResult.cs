namespace Libert.AI;

/// <summary>
/// Outcome of one level advance. A frozen result is successful, consumes no
/// logical time, and returns the exact input state; it never creates a
/// catch-up obligation for a later projected advance.
/// </summary>
public readonly record struct NpcSimulationResult(
    NpcObjectiveState State,
    long ConsumedTicks,
    bool IsFrozen);
