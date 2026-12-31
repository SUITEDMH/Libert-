using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Core.Activities;

/// <summary>Immutable inputs for one activity invocation.</summary>
public readonly record struct ActivityContext
{
    public ActivityContext(
        ActivityDefinition definition,
        SessionId sessionId,
        EntityId actor,
        SimulationInstant instant,
        EntityId? target = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (sessionId.IsEmpty)
            throw new ArgumentException("A non-empty session ID is required.", nameof(sessionId));
        if (actor.IsEmpty)
            throw new ArgumentException("A non-empty actor ID is required.", nameof(actor));
        if (target is { } targetId && targetId.IsEmpty)
            throw new ArgumentException("A target ID cannot be empty.", nameof(target));
        if (instant.Ticks < 0)
            throw new ArgumentOutOfRangeException(nameof(instant),
                "Activity time cannot be negative.");

        Definition = definition;
        SessionId = sessionId;
        Actor = actor;
        Instant = instant;
        Target = target;
    }

    public ActivityDefinition Definition { get; }
    public SessionId SessionId { get; }
    public EntityId Actor { get; }
    public EntityId? Target { get; }
    public SimulationInstant Instant { get; }
}
