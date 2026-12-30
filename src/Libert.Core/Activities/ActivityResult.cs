using Libert.Core.Messaging;
using Libert.Core.Results;

namespace Libert.Core.Activities;

public enum ActivityResultStatus : byte
{
    /// <summary>An uninitialized result; it is never a successful invocation.</summary>
    Invalid = 0,
    Completed = 1,
    Refused = 2,
    Failed = 3
}

/// <summary>
/// Explicit outcome of an activity invocation. Refusal and failure carry an
/// error; a completed invocation can report the domain events it produced.
/// Deferred effects are intentionally not executed or hidden in this contract.
/// </summary>
public sealed record ActivityResult
{
    private ActivityResult(
        ActivityResultStatus status,
        Error? error,
        IReadOnlyList<IDomainEvent> events)
    {
        if (status == ActivityResultStatus.Invalid)
            throw new ArgumentOutOfRangeException(nameof(status));
        if (status is ActivityResultStatus.Refused or ActivityResultStatus.Failed
            && error is null)
            throw new ArgumentNullException(nameof(error),
                "A refused or failed activity result requires an error.");
        if (status == ActivityResultStatus.Completed && error is not null)
            throw new ArgumentException("A completed result cannot carry an error.", nameof(error));
        if (events.Any(domainEvent => domainEvent is null))
            throw new ArgumentException("Activity events cannot contain null.", nameof(events));

        Status = status;
        Error = error;
        // Keep the result independent from a mutable list owned by a caller.
        Events = Array.AsReadOnly(events.ToArray());
    }

    public ActivityResultStatus Status { get; }
    public Error? Error { get; }
    public IReadOnlyList<IDomainEvent> Events { get; }

    public static ActivityResult Completed(IReadOnlyList<IDomainEvent>? events = null)
        => new(ActivityResultStatus.Completed, null,
            events ?? Array.Empty<IDomainEvent>());

    public static ActivityResult Refused(Error error)
        => new(ActivityResultStatus.Refused,
            error ?? throw new ArgumentNullException(nameof(error)),
            Array.Empty<IDomainEvent>());

    public static ActivityResult Failed(Error error)
        => new(ActivityResultStatus.Failed,
            error ?? throw new ArgumentNullException(nameof(error)),
            Array.Empty<IDomainEvent>());
}
