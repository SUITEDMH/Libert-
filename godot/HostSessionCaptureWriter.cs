using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Simulation.Sessions;

namespace Libert.Host;

/// <summary>
/// Keeps the session's single ordered save queue, while giving checkpoints a
/// dedicated destination. Every other snapshot keeps the legacy default writer.
/// </summary>
internal sealed class HostSessionCaptureWriter : ISessionCaptureWriter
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
        var writer = capture.Kind == SnapshotKind.Checkpoint
            ? _checkpointWriter
            : _defaultWriter;
        return writer.WriteAsync(capture, cancellationToken);
    }
}
