using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;

namespace Libert.Persistence.Snapshots;

/// <summary>
/// Versioned serialized state for one simulation session.
/// PayloadJson is a JSON object owned by the application and opaque at this layer.
/// The store checks it in the background, because reading a large one takes time.
/// GameVersion, UniverseContext and IntegrityStatus are the metadata ARCH-001 §12
/// requires beside the payload (SES-023).
/// </summary>
public sealed record SessionSnapshot
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Status of a save the store wrote in one transaction.</summary>
    public const string IntegrityStatusComplete = "complete";

    /// <summary>Status of a row that predates the integrity column (migration v3).</summary>
    public const string IntegrityStatusLegacy = "legacy";

    public SnapshotId Id { get; }
    public SessionId SessionId { get; }
    public SnapshotKind Kind { get; }
    public int FormatVersion { get; }
    public SimulationInstant SimulationInstant { get; }
    public DateTimeOffset SavedAtUtc { get; }
    public string PayloadJson { get; }

    /// <summary>Version of the game that wrote the save, non-empty (host supplied).</summary>
    public string GameVersion { get; }

    /// <summary>Universe and era of the save, or null for a legacy/unlabelled snapshot.</summary>
    public string? UniverseContext { get; }

    /// <summary><see cref="IntegrityStatusComplete"/> or <see cref="IntegrityStatusLegacy"/>.</summary>
    public string IntegrityStatus { get; }

    /// <summary>Player slot containing this snapshot. Legacy rows migrate to default.</summary>
    public SaveSlotId SlotId { get; }

    /// <summary>Optional player-facing label. It is metadata, not capture content.</summary>
    public SaveName? Name { get; }

    public SessionSnapshot(
        SnapshotId id,
        SessionId sessionId,
        SnapshotKind kind,
        int formatVersion,
        SimulationInstant simulationInstant,
        DateTimeOffset savedAtUtc,
        string payloadJson,
        string gameVersion,
        string? universeContext,
        string integrityStatus,
        SaveSlotId? slotId = null,
        SaveName? name = null)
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
        ArgumentException.ThrowIfNullOrWhiteSpace(gameVersion);
        if (universeContext is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(universeContext);
        if (integrityStatus is not (IntegrityStatusComplete or IntegrityStatusLegacy))
            throw new ArgumentOutOfRangeException(nameof(integrityStatus),
                $"Unknown integrity status '{integrityStatus}'.");
        var slot = slotId ?? SaveSlotId.Default;
        if (slot.IsEmpty)
            throw new ArgumentException("A non-empty save slot ID is required.", nameof(slotId));

        Id = id;
        SessionId = sessionId;
        Kind = kind;
        FormatVersion = formatVersion;
        SimulationInstant = simulationInstant;
        SavedAtUtc = savedAtUtc.ToUniversalTime();
        PayloadJson = payloadJson;
        GameVersion = gameVersion;
        UniverseContext = universeContext;
        IntegrityStatus = integrityStatus;
        SlotId = slot;
        Name = name;
    }
}
