using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.World;

/// <summary>The world turned from one season into the next.</summary>
public sealed record SeasonChanged(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    Season Previous,
    Season Current) : IDomainEvent;

/// <summary>The drawn weather of the day changed.</summary>
public sealed record WeatherChanged(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    WeatherKind Previous,
    WeatherKind Current) : IDomainEvent;

/// <summary>Factories with the contract defaults the systems share.</summary>
public static class ClimateEvents
{
    public static SeasonChanged SeasonTurn(
        Season previous, Season current, SimulationInstant when,
        SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            previous, current);

    public static WeatherChanged WeatherTurn(
        WeatherKind previous, WeatherKind current, SimulationInstant when,
        SessionId sessionId)
        => new(EventId.New(), 1, when, sessionId, Guid.NewGuid(),
            previous, current);
}
