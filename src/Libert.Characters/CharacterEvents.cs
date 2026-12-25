using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>A child entered the world (ARCH-001 §12).</summary>
public sealed record CharacterBorn(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Character,
    string Name) : IDomainEvent;

/// <summary>A life ended, at the age the clock had reached.</summary>
public sealed record CharacterDied(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    EntityId Character,
    string Name,
    int AgeYears) : IDomainEvent;

/// <summary>Factories with the contract defaults the host and systems share.</summary>
public static class CharacterEvents
{
    public static CharacterBorn Born(
        EntityId character, string name, SimulationInstant when,
        SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            character, name);

    public static CharacterDied Died(
        EntityId character, string name, int ageYears,
        SimulationInstant when, SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            character, name, ageYears);
}
