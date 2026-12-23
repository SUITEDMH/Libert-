using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;

namespace Libert.Persistence.Snapshots;

/// <summary>Description of a save, without its content.</summary>
public sealed record SnapshotInfo(
    SnapshotId Id,
    SessionId SessionId,
    SnapshotKind Kind,
    int FormatVersion,
    SimulationInstant SimulationInstant,
    DateTimeOffset SavedAtUtc);
