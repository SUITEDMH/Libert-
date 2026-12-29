using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>Two families formed a mutual alliance.</summary>
public sealed record FamilyAllianceFormed(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId OtherFamily) : IDomainEvent;

/// <summary>Two families explicitly dissolved their alliance.</summary>
public sealed record FamilyAllianceDissolved(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId OtherFamily) : IDomainEvent;

/// <summary>Factories with the contract defaults shared by alliance events.</summary>
public static class AllianceEvents
{
    public static FamilyAllianceFormed Formed(
        EntityId family, EntityId otherFamily, SimulationInstant when,
        SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            family, otherFamily);

    public static FamilyAllianceDissolved Dissolved(
        EntityId family, EntityId otherFamily, SimulationInstant when,
        SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            family, otherFamily);
}
