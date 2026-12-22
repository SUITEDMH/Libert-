using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Core.Messaging;

/// <summary>
/// Represents an immutable fact that has already occurred in a simulation session.
/// </summary>
public interface IDomainEvent
{
    EventId Id { get; }
    int Version { get; }
    SimulationInstant OccurredAt { get; }
    SessionId SessionId { get; }
    Guid CorrelationId { get; }
}
