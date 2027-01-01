using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>An explicit heir designation was recorded on a family.</summary>
public sealed record FamilyHeirDesignated(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId Heir) : IDomainEvent;

/// <summary>The designated heir or automatic descendant became head after the previous head died.</summary>
public sealed record FamilyHeadChanged(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId PreviousHead,
    EntityId NewHead) : IDomainEvent;

/// <summary>The head died without an eligible designated heir.</summary>
public sealed record FamilyHeadVacant(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Family,
    EntityId PreviousHead) : IDomainEvent;

/// <summary>Factories with the contract defaults shared by family events.</summary>
public static class FamilyEvents
{
    public static FamilyHeirDesignated HeirDesignated(
        EntityId family, EntityId heir, SimulationInstant when,
        SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(), family, heir);

    public static FamilyHeadChanged HeadChanged(
        EntityId family, EntityId previousHead, EntityId newHead,
        SimulationInstant when, SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            family, previousHead, newHead);

    public static FamilyHeadVacant HeadVacant(
        EntityId family, EntityId previousHead,
        SimulationInstant when, SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            family, previousHead);
}
