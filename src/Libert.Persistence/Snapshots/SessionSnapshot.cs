using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;

namespace Libert.Persistence.Snapshots;

/// <summary>
/// Versioned serialized state for one simulation session.
/// PayloadJson is a JSON object owned by the application and opaque at this layer.
/// The store checks it in the background, because reading a large one takes time.
/// </summary>
public sealed record SessionSnapshot
{
    public const int CurrentFormatVersion = 1;

    public SnapshotId Id { get; }
    public SessionId SessionId { get; }
    public SnapshotKind Kind { get; }
    public int FormatVersion { get; }
    public SimulationInstant SimulationInstant { get; }
    public DateTimeOffset SavedAtUtc { get; }
    public string PayloadJson { get; }

    public SessionSnapshot(
        SnapshotId id,
        SessionId sessionId,
        SnapshotKind kind,
        int formatVersion,
        SimulationInstant simulationInstant,
        DateTimeOffset savedAtUtc,
        string payloadJson)
    {
        if (id.IsEmpty)
            throw new ArgumentException("A non-empty snapshot ID is required.", nameof(id));
        if (sessionId.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(sessionId));
        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (formatVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(formatVersion));
        if (simulationInstant.Ticks < 0)
            throw new ArgumentOutOfRangeException(nameof(simulationInstant));
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        Id = id;
        SessionId = sessionId;
        Kind = kind;
        FormatVersion = formatVersion;
        SimulationInstant = simulationInstant;
        SavedAtUtc = savedAtUtc.ToUniversalTime();
        PayloadJson = payloadJson;
    }
}
