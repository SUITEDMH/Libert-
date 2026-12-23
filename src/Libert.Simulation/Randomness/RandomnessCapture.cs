using System.Collections.Immutable;

namespace Libert.Simulation.Randomness;

/// <summary>
/// Randomness of one session at a save: the seed every stream is derived from,
/// and the state of the streams that already exist. A stream never touched
/// before the save needs no entry: it is derived again from the same seed and
/// resumes the very same numbers.
/// </summary>
public sealed record RandomnessCapture(
    ulong SessionSeed,
    ImmutableArray<RandomStateCapture> Streams);
