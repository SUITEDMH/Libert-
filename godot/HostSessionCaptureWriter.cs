using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>
/// Keeps the session's single ordered save queue, while giving checkpoints a
/// dedicated destination. Every other snapshot keeps the legacy default writer.
/// </summary>
internal sealed class HostSessionCaptureWriter : INamedSessionCaptureWriter
{
    private readonly ISessionCaptureWriter _defaultWriter;
    private readonly ISessionCaptureWriter _checkpointWriter;

    public HostSessionCaptureWriter(
        ISessionCaptureWriter defaultWriter,
        ISessionCaptureWriter checkpointWriter)
    {
        _defaultWriter = defaultWriter ?? throw new ArgumentNullException(nameof(defaultWriter));
        _checkpointWriter = checkpointWriter ?? throw new ArgumentNullException(nameof(checkpointWriter));
    }

    public ValueTask<Result> WriteAsync(
        SessionCapture capture,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(capture);
        var writer = WriterFor(capture);
        return writer.WriteAsync(capture, cancellationToken);
    }

    public ValueTask<Result> WriteAsync(
        SessionCapture capture,
        string saveName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(saveName);
        var writer = WriterFor(capture);
        if (writer is INamedSessionCaptureWriter namedWriter)
            return namedWriter.WriteAsync(capture, saveName, cancellationToken);

        return ValueTask.FromResult(Result.Failure(new Error(
            "session.save_name_not_supported",
            "This destination does not support a player-facing save name.",
            ErrorSeverity.Error)));
    }

    private ISessionCaptureWriter WriterFor(SessionCapture capture)
        => capture.Kind == SnapshotKind.Checkpoint ? _checkpointWriter : _defaultWriter;
}
