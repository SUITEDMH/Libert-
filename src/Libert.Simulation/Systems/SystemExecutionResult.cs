using Libert.Core.Results;

namespace Libert.Simulation.Systems;

public enum SystemExecutionStatus : byte
{
    Completed = 0,
    Skipped = 1,
    Failed = 2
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
