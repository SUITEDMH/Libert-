using Libert.Core.Results;

namespace Libert.Simulation.Systems;

public enum SystemExecutionStatus : byte
{
    /// <summary>Value of an uninitialized result, which counts as a failure.</summary>
    Invalid = 0,
    Completed = 1,
    Skipped = 2,
    Failed = 3
}

/// <summary>Outcome of one synchronous system execution.</summary>
public readonly record struct SystemExecutionResult
{
    public SystemExecutionStatus Status { get; }
    public Error? Error { get; }

    /// <summary>
    /// Set by <see cref="CompletedWithPauseRequest"/>: the system asks the
    /// session to pause once this tick has ended (ARCH-005 §6). The session
    /// honours the request only if the tick completes.
    /// </summary>
    public bool PauseRequested { get; }

    private SystemExecutionResult(
        SystemExecutionStatus status, Error? error, bool pauseRequested = false)
        => (Status, Error, PauseRequested) = (status, error, pauseRequested);

    public static SystemExecutionResult Completed()
        => new(SystemExecutionStatus.Completed, null);

    /// <summary>
    /// Completes the system's work and asks the session to pause after the
    /// tick in progress: no later tick starts, and the pending time stays.
    /// </summary>
    public static SystemExecutionResult CompletedWithPauseRequest()
        => new(SystemExecutionStatus.Completed, null, pauseRequested: true);

    public static SystemExecutionResult Skipped()
        => new(SystemExecutionStatus.Skipped, null);

    public static SystemExecutionResult Failed(Error error)
        => new(SystemExecutionStatus.Failed,
            error ?? throw new ArgumentNullException(nameof(error)));
}
