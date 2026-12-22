using Libert.Core.Results;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Writes captures in the background, one at a time and in the order in which they were
/// made, because the last one written is the one that is loaded.
/// </summary>
internal sealed class SessionSaveQueue(ISessionCaptureWriter writer, IMonotonicTimeSource timeSource)
{
    private volatile SessionSaveReport? _lastReport;

    /// <summary>Outcome of the last save that ended without being cancelled.</summary>
    public SessionSaveReport? LastReport => _lastReport;

    /// <summary>
    /// Last capture added, so every other one has ended when it does. The session only
    /// uses it and Add while it owns its lock, or once it can no longer be saved.
    /// </summary>
    public Task LastWrite { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Adds a capture. The task succeeds only once the writer has confirmed it, and is
    /// cancelled only if nothing was written.
    /// </summary>
    public Task<Result> Add(SessionCapture capture, CancellationToken cancellationToken)
    {
        var capturedAt = timeSource.GetTimestamp();
        var previous = LastWrite;
        var write = Task.Run(async () =>
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();
            var result = await WriteAsync(capture, cancellationToken).ConfigureAwait(false);

            _lastReport = new SessionSaveReport(capture.Kind, capture.Instant,
                timeSource.GetElapsedTime(capturedAt, timeSource.GetTimestamp()), result.Error);
            return result;
        }, CancellationToken.None);

        LastWrite = write;
        return write;
    }

    private async Task<Result> WriteAsync(
        SessionCapture capture, CancellationToken cancellationToken)
    {
        try
        {
            var result = await writer.WriteAsync(capture, cancellationToken).ConfigureAwait(false);
            return result.IsSuccess || result.IsFailure
                ? result
                : Result.Failure(new Error("session.save_not_confirmed",
                    "The writer returned a result that is neither a success nor a failure.",
                    ErrorSeverity.Error));
        }
        catch (Exception exception) when (
            exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Result.Failure(Error.FromException("session.save_exception",
                "The save failed unexpectedly", ErrorSeverity.Error, exception));
        }
    }
}
