using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>A family declared an active conflict with another family.</summary>
public sealed record FamilyConflictDeclared(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId OtherFamily,
    FamilyConflictLevel Level) : IDomainEvent;

/// <summary>An active conflict moved to a more severe level.</summary>
public sealed record FamilyConflictEscalated(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId OtherFamily,
    FamilyConflictLevel PreviousLevel,
    FamilyConflictLevel Level) : IDomainEvent;

/// <summary>An active conflict was explicitly resolved.</summary>
public sealed record FamilyConflictResolved(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId OtherFamily) : IDomainEvent;

/// <summary>Factories with the contract defaults shared by conflict events.</summary>
public static class ConflictEvents
{
    public static FamilyConflictDeclared Declared(
        EntityId family, EntityId otherFamily, FamilyConflictLevel level,
        SimulationInstant when, SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            family, otherFamily, level);

    public static FamilyConflictEscalated Escalated(
        EntityId family, EntityId otherFamily,
        FamilyConflictLevel previousLevel, FamilyConflictLevel level,
        SimulationInstant when, SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            family, otherFamily, previousLevel, level);

    public static FamilyConflictResolved Resolved(
        EntityId family, EntityId otherFamily,
        SimulationInstant when, SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            family, otherFamily);
}
