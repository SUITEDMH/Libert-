using System.Buffers.Binary;
using System.Collections.Immutable;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Simulation.Randomness;

/// <summary>
/// Owns the random streams of one session. The host creates it, optionally with
/// a seed it chose, and the coordinator starts or restores it; systems receive
/// their stream from it by name when they are composed. Streams are created on
/// demand from the session seed, so the same seed and name always give the same
/// numbers. There is no global generator anywhere in the rules.
/// </summary>
public sealed class SimulationRandomness
{
    private readonly Dictionary<ContentId, SimulationRandomStream> _streams = [];
    private ulong? _sessionSeed;
    private bool _restored;

    public SimulationRandomness()
    {
    }

    /// <summary>Keeps a seed chosen by the host, for a reproducible session.</summary>
    public SimulationRandomness(ulong sessionSeed)
        => _sessionSeed = sessionSeed;

    /// <summary>Seed of the session, once it has started or been restored.</summary>
    public ulong? SessionSeed => _sessionSeed;

    /// <summary>
    /// Starts the randomness of a new session: keeps a seed the host chose, or
    /// makes one from a fresh GUID. Safe to call again, which keeps the seed.
    /// </summary>
    public ulong StartSession()
    {
        _sessionSeed ??= MakeSeed();
        return _sessionSeed.Value;
    }

    /// <summary>
    /// Stream of one name, created from the session seed on first use. The
    /// randomness must have started or been restored first.
    /// </summary>
    public SimulationRandomStream ForSystem(ContentId systemId)
    {
        if (systemId.Value is null || systemId.Value.Length == 0)
            throw new ArgumentException("A valid stream name is required.", nameof(systemId));
        if (_sessionSeed is not { } seed)
            throw new InvalidOperationException(
                "The randomness of the session must be started before asking for a stream.");

        if (!_streams.TryGetValue(systemId, out var stream))
        {
            stream = SimulationRandomStream.Derive(seed, systemId.Value);
            _streams.Add(systemId, stream);
        }

        return stream;
    }

    /// <summary>
    /// Builds an entity-id factory drawing two numbers of the dedicated
    /// "entities" stream: a session restored from the same capture continues
    /// the same id sequence, and a replay from the same seed reproduces it.
    /// The stream is resolved on each draw, so the factory may be built before
    /// the session starts; drawing before that refuses.
    /// </summary>
    public Func<EntityId> CreateEntityIdFactory()
        => () =>
        {
            var stream = ForSystem(ContentId.Parse("entities"));
            Span<byte> bytes = stackalloc byte[16];
            BinaryPrimitives.WriteUInt64LittleEndian(bytes[..8], stream.NextUInt64());
            BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], stream.NextUInt64());
            return new EntityId(new Guid(bytes));
        };

    /// <summary>
    /// The seed and the state of every stream created so far, in a stable order.
    /// It refuses a randomness that has not started.
    /// </summary>
    public Result<RandomnessCapture> CaptureState()
    {
        if (_sessionSeed is not { } seed)
            return Result<RandomnessCapture>.Failure(new Error("randomness.not_started",
                "The randomness of the session has not started.", ErrorSeverity.Error));

        var builder = ImmutableArray.CreateBuilder<RandomStateCapture>(_streams.Count);
        foreach (var (id, stream) in _streams.OrderBy(
                     pair => pair.Key.Value, StringComparer.Ordinal))
        {
            var (state0, state1, state2, state3) = stream.GetState();
            builder.Add(new RandomStateCapture(
                id,
                SimulationRandomStream.AlgorithmName,
                SimulationRandomStream.AlgorithmVersion,
                state0, state1, state2, state3));
        }

        return Result<RandomnessCapture>.Success(
            new RandomnessCapture(seed, builder.MoveToImmutable()));
    }

    /// <summary>
    /// Applies a capture to a fresh randomness: the captured seed replaces any
    /// seed the host had chosen, and each stream resumes exactly where it was.
    /// An unknown algorithm, another version, a duplicate or an all-zero state
    /// refuses the whole restore. The caller discards the session when this fails.
    /// </summary>
    public Result RestoreState(RandomnessCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);

        if (_restored)
            return Result.Failure(new Error("randomness.already_restored",
                "The randomness can only be restored once.", ErrorSeverity.Error));

        if (capture.Streams.IsDefault)
            return Result.Failure(new Error("randomness.restore_invalid_capture",
                "The captured stream list is not initialized.", ErrorSeverity.Error));

        var seen = new HashSet<ContentId>();
        foreach (var entry in capture.Streams)
        {
            if (entry is null)
                return Result.Failure(new Error("randomness.restore_invalid_capture",
                    "The captured stream list contains a null entry.", ErrorSeverity.Error));
            if (!ContentId.TryParse(entry.StreamId.Value, out _)
                || !seen.Add(entry.StreamId))
                return Result.Failure(new Error("randomness.restore_invalid_capture",
                    $"The captured stream '{entry.StreamId}' is invalid or duplicated.",
                    ErrorSeverity.Error));
            if (entry.Algorithm != SimulationRandomStream.AlgorithmName
                || entry.AlgorithmVersion != SimulationRandomStream.AlgorithmVersion)
                return Result.Failure(new Error("randomness.restore_version_mismatch",
                    $"Stream '{entry.StreamId}' was saved with " +
                    $"'{entry.Algorithm}' version {entry.AlgorithmVersion}.",
                    ErrorSeverity.Error));
            if ((entry.State0 | entry.State1 | entry.State2 | entry.State3) == 0)
                return Result.Failure(new Error("randomness.restore_invalid_capture",
                    $"Stream '{entry.StreamId}' has an all-zero state.",
                    ErrorSeverity.Error));
        }

        _sessionSeed = capture.SessionSeed;
        foreach (var entry in capture.Streams)
        {
            _streams[entry.StreamId] = new SimulationRandomStream(
                entry.State0, entry.State1, entry.State2, entry.State3);
        }

        _restored = true;
        return Result.Success();
    }

    /// <summary>Seed of a brand-new session, taken from a GUID so nothing global is used.</summary>
    private static ulong MakeSeed()
    {
        var guid = Guid.NewGuid().ToByteArray();
        var low = BitConverter.ToUInt64(guid, 0);
        var high = BitConverter.ToUInt64(guid, 8);
        return low ^ high;
    }
}
