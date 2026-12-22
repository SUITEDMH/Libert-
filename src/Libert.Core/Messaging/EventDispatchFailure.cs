using Libert.Core.Identity;

namespace Libert.Core.Messaging;

/// <summary>
/// Describes a subscriber failure without preventing other subscribers from running.
/// </summary>
public sealed record EventDispatchFailure(
    EventId EventId,
    Type EventType,
    string SubscriberId,
    Exception Exception);
