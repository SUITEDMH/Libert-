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
}
