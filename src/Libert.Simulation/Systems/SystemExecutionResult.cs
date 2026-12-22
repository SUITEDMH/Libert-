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

    private SystemExecutionResult(SystemExecutionStatus status, Error? error)
        => (Status, Error) = (status, error);

    public static SystemExecutionResult Completed()
        => new(SystemExecutionStatus.Completed, null);

    public static SystemExecutionResult Skipped()
        => new(SystemExecutionStatus.Skipped, null);

    public static SystemExecutionResult Failed(Error error)
        => new(SystemExecutionStatus.Failed,
            error ?? throw new ArgumentNullException(nameof(error)));
}
