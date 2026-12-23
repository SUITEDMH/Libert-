using Libert.Core.Identity;

namespace Libert.Simulation.Randomness;

/// <summary>
/// State of one random stream at a save. The algorithm and its version travel
/// with the state, so a restore made with different rules is refused instead of
/// silently continuing with other numbers (ARCH-005 §7.1).
/// </summary>
public sealed record RandomStateCapture(
    ContentId StreamId,
    string Algorithm,
    int AlgorithmVersion,
    ulong State0,
    ulong State1,
    ulong State2,
    ulong State3);
