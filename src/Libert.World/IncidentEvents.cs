using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.World;

/// <summary>An incident struck a target: the fact is on the record.</summary>
public sealed record IncidentOccurred(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    ContentId Kind,
    EntityId Target,
    int Magnitude) : IDomainEvent;

/// <summary>Factories with the contract defaults the systems share.</summary>
public static class IncidentEvents
{
    /// <summary>Kind of the struck-by-a-storm incident.</summary>
    public static readonly ContentId StormDamage =
        ContentId.Parse("ai.incident.storm_damage");

    public static IncidentOccurred Struck(
        ContentId kind, EntityId target, int magnitude,
        SimulationInstant when, SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            kind, target, magnitude);
}
