using Libert.Content;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Composition;

/// <summary>An explicit, traceable activity execution fact.</summary>
public sealed record ContentActivityExecuted(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    ContentId Definition,
    int DefinitionVersion,
    EntityId Actor,
    EntityId? Target,
    ContentActivityAction Action) : IDomainEvent;

/// <summary>The observable outcome of one risky activity attempt.</summary>
public sealed record ContentActivityRiskResolved(
    EventId Id,
    int Version,
    SimulationInstant OccurredAt,
    SessionId SessionId,
    Guid CorrelationId,
    ContentId Definition,
    int DefinitionVersion,
    EntityId Actor,
    EntityId? Target,
    ContentActivityAction Action,
    bool Success) : IDomainEvent;

public static class ContentActivityEvents
{
    public static ContentActivityExecuted Executed(
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid? correlationId = null)
        => new(
            EventId.New(), 1, context.Instant, context.SessionId,
            correlationId ?? Guid.NewGuid(),
            context.Definition.Id, definition.Definition.Version,
            context.Actor, context.Target, definition.Action);

    public static ContentActivityRiskResolved RiskResolved(
        ActivityContext context,
        ContentActivityDefinition definition,
        Guid correlationId,
        bool success)
        => new(
            EventId.New(), 1, context.Instant, context.SessionId, correlationId,
            context.Definition.Id, definition.Definition.Version,
            context.Actor, context.Target, definition.Action, success);
}
