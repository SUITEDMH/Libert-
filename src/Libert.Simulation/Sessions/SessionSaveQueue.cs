using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Time;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Builds and writes captures in the background, one at a time and in the order
/// in which they were made, because the last one written is the one that is
/// loaded. The capture is built by a factory invoked here, off the session
/// lock, so an expensive encoding never holds the ticks (SES-022).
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
    /// Adds a save. The factory runs on the background chain, after the saves
    /// already added: a refused build changes nothing. The task succeeds only
    /// once the writer has confirmed the write, and is cancelled only if
    /// nothing was written.
    /// </summary>
    public Task<Result> Add(
        Func<Result<SessionCapture>> buildCapture,
        SnapshotKind kind,
        SimulationInstant instant,
        string? saveName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(buildCapture);

        var capturedAt = timeSource.GetTimestamp();
        var previous = LastWrite;
        var write = Task.Run(async () =>
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            cancellationToken.ThrowIfCancellationRequested();

            Result<SessionCapture> built;
            try
            {
                built = buildCapture();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                built = Result<SessionCapture>.Failure(
                    Error.FromException("session.save_exception",
                        "The save failed unexpectedly", ErrorSeverity.Error, exception));
            }

            var elapsed = () => timeSource.GetElapsedTime(capturedAt, timeSource.GetTimestamp());

            if (built.IsFailure)
            {
                // The capture was never written: report the refusal like a failed write.
                _lastReport = new SessionSaveReport(kind, instant, elapsed(), built.Error);
                return Result.Failure(built.Error!);
            }

            var capture = built.Value;
            var result = await WriteAsync(capture, saveName, cancellationToken).ConfigureAwait(false);

            _lastReport = new SessionSaveReport(capture.Kind, capture.Instant,
                elapsed(), result.Error);
            return result;
        }, CancellationToken.None);

        LastWrite = write;
        return write;
    }

    private async Task<Result> WriteAsync(
        SessionCapture capture,
        string? saveName,
        CancellationToken cancellationToken)
    {
        try
        {
            if (saveName is not null && writer is not INamedSessionCaptureWriter)
            {
                return Result.Failure(new Error("session.save_name_not_supported",
                    "This capture writer does not support a player-facing save name.",
                    ErrorSeverity.Error));
            }

            var result = writer is INamedSessionCaptureWriter namedWriter && saveName is not null
                ? await namedWriter.WriteAsync(capture, saveName, cancellationToken).ConfigureAwait(false)
                : await writer.WriteAsync(capture, cancellationToken).ConfigureAwait(false);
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
