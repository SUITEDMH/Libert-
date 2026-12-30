using Libert.Core.Results;

namespace Libert.Simulation.Sessions;

/// <summary>
/// Stores the captures of a session. The host provides it, so that the simulation
/// does not depend on a database.
/// </summary>
public interface ISessionCaptureWriter
{
    /// <summary>
    /// Stores one capture. It succeeds only once the capture is written for good, and
    /// leaves nothing behind when it fails or is cancelled.
    /// The session calls it in the background, for one capture at a time. It must give up
    /// by itself when the storage does not answer, because a stop waits for it.
    /// </summary>
    ValueTask<Result> WriteAsync(SessionCapture capture, CancellationToken cancellationToken);
}

/// <summary>
/// A capture writer that can also store the player-facing name of a save.
/// Simulation keeps the name opaque; the writer owns its validation and storage.
/// </summary>
public interface INamedSessionCaptureWriter : ISessionCaptureWriter
{
    /// <summary>Stores one capture with its explicit player-facing name.</summary>
    ValueTask<Result> WriteAsync(
        SessionCapture capture,
        string saveName,
        CancellationToken cancellationToken);
}
