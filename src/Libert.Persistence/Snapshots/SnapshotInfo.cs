using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;

namespace Libert.Persistence.Snapshots;

/// <summary>Description of a save, without its content.</summary>
public sealed record SnapshotInfo
{
    public SnapshotInfo(
        SnapshotId id,
        SessionId sessionId,
        SnapshotKind kind,
        int formatVersion,
        SimulationInstant simulationInstant,
        DateTimeOffset savedAtUtc)
        : this(id, sessionId, kind, formatVersion, simulationInstant, savedAtUtc,
            SaveSlotId.Default, name: null)
    {
    }

    public SnapshotInfo(
        SnapshotId id,
        SessionId sessionId,
        SnapshotKind kind,
        int formatVersion,
        SimulationInstant simulationInstant,
        DateTimeOffset savedAtUtc,
        SaveSlotId slotId,
        SaveName? name = null)
    {
        if (slotId.IsEmpty)
            throw new ArgumentException("A non-empty save slot ID is required.", nameof(slotId));

        Id = id;
        SessionId = sessionId;
        Kind = kind;
        FormatVersion = formatVersion;
        SimulationInstant = simulationInstant;
        SavedAtUtc = savedAtUtc;
        SlotId = slotId;
        Name = name;
    }

    public SnapshotId Id { get; init; }
    public SessionId SessionId { get; init; }
    public SnapshotKind Kind { get; init; }
    public int FormatVersion { get; init; }
    public SimulationInstant SimulationInstant { get; init; }
    public DateTimeOffset SavedAtUtc { get; init; }
    public SaveSlotId SlotId { get; init; }
    public SaveName? Name { get; init; }
}
