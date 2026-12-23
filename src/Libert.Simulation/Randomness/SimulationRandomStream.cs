using System.Text;
using Libert.Core.Identity;

namespace Libert.Simulation.Randomness;

/// <summary>
/// One random stream of a simulation, with an explicit algorithm so that a save
/// states exactly what produced its numbers. The generator is xoshiro256++, its
/// state is four 64-bit words, and every stream of a session is derived from the
/// session seed and its name: the same seed and name always give the same
/// numbers, on any machine and in any order of creation. The algorithm and its
/// version are part of the save; a different version is refused on restore.
/// </summary>
public sealed class SimulationRandomStream
{
    public const string AlgorithmName = "xoshiro256++";
    public const int AlgorithmVersion = 1;

    private const ulong FnvOffsetBasis = 0xCBF29CE484222325;
    private const ulong FnvPrime = 0x100000001B3;
    private const ulong GoldenRatio = 0x9E3779B97F4A7C15;

    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    /// <summary>Builds a stream from a captured state. An all-zero state is refused.</summary>
    public SimulationRandomStream(ulong state0, ulong state1, ulong state2, ulong state3)
    {
        if ((state0 | state1 | state2 | state3) == 0)
            throw new ArgumentOutOfRangeException(
                nameof(state0), "The state of a random stream cannot be all zero.");

        _s0 = state0;
        _s1 = state1;
        _s2 = state2;
        _s3 = state3;
    }

    /// <summary>
    /// The stream of one name inside a session: the name is hashed, mixed with the
    /// session seed, and expanded into the initial state. Names that differ give
    /// unrelated streams.
    /// </summary>
    public static SimulationRandomStream Derive(ulong sessionSeed, string streamName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamName);

        var hash = FnvOffsetBasis;
        foreach (var character in Encoding.UTF8.GetBytes(streamName))
        {
            hash ^= character;
            hash *= FnvPrime;
        }

        var mixing = sessionSeed ^ hash;
        var state0 = SplitMix64(ref mixing);
        var state1 = SplitMix64(ref mixing);
        var state2 = SplitMix64(ref mixing);
        var state3 = SplitMix64(ref mixing);

        // Astronomically unlikely with a good mix, but a stream must never be
        // handed an all-zero state, which would repeat the same number forever.
        return (state0 | state1 | state2 | state3) == 0
            ? new SimulationRandomStream(GoldenRatio, 0, 0, 0)
            : new SimulationRandomStream(state0, state1, state2, state3);
    }

    /// <summary>The next number of the stream. Advancing is the only way to consume it.</summary>
    public ulong NextUInt64()
    {
        var result = Rotl(_s0 + _s3, 23) + _s0;
        var t = _s1 << 17;

        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= t;
        _s3 = Rotl(_s3, 45);

        return result;
    }

    /// <summary>Uniform number in [minInclusive, maxExclusive), rejected until unbiased.</summary>
    public int NextInt32(int minInclusive, int maxExclusive)
    {
        if (minInclusive >= maxExclusive)
            throw new ArgumentOutOfRangeException(
                nameof(maxExclusive), "The upper bound must be greater than the lower bound.");

        var range = (ulong)((long)maxExclusive - minInclusive);
        var threshold = (0UL - range) % range;
        ulong value;
        do
        {
            value = NextUInt64();
        }
        while (value < threshold);

        return minInclusive + (int)(value % range);
    }

    /// <summary>Uniform number in [0, 1), with 53 bits of precision.</summary>
    public double NextDouble()
        => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>The state a save must keep to resume this stream exactly.</summary>
    public (ulong State0, ulong State1, ulong State2, ulong State3) GetState()
        => (_s0, _s1, _s2, _s3);

    private static ulong Rotl(ulong value, int count)
        => (value << count) | (value >> (64 - count));

    private static ulong SplitMix64(ref ulong state)
    {
        var z = state += GoldenRatio;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}
