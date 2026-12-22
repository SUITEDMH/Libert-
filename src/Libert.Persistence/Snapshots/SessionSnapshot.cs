using System.Text.Json;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Persistence.Snapshots;

/// <summary>
/// Versioned serialized state for one simulation session.
/// PayloadJson is an opaque, application-owned JSON document at this layer.
/// </summary>
public sealed record SessionSnapshot
{
    public const int CurrentFormatVersion = 1;

    public SessionId SessionId { get; }
    public int FormatVersion { get; }
    public SimulationInstant SimulationInstant { get; }
    public DateTimeOffset SavedAtUtc { get; }
    public string PayloadJson { get; }

    public SessionSnapshot(
        SessionId sessionId,
        int formatVersion,
        SimulationInstant simulationInstant,
        DateTimeOffset savedAtUtc,
        string payloadJson)
    {
        if (sessionId.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(sessionId));
        if (formatVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(formatVersion));
        if (simulationInstant.Ticks < 0)
            throw new ArgumentOutOfRangeException(nameof(simulationInstant));
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        using var document = JsonDocument.Parse(payloadJson);
        SessionId = sessionId;
        FormatVersion = formatVersion;
        SimulationInstant = simulationInstant;
        SavedAtUtc = savedAtUtc.ToUniversalTime();
        PayloadJson = payloadJson;
    }
}
