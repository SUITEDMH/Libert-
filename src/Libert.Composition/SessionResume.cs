using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Libert.Simulation.Sessions;

namespace Libert.Composition;

/// <summary>What the host can do with the saves it found at startup.</summary>
public enum ResumeOutcome : byte
{
    /// <summary>Nothing to resume: the host starts a new game.</summary>
    Fresh = 0,

    /// <summary>A capture was read and checked: the host can open a session on it.</summary>
    Resumable = 1,

    /// <summary>There is a save, and it cannot be used: the host starts fresh and says why.</summary>
    Refused = 2
}

/// <summary>
/// The decision the host needs before it builds anything: is there a save, can it
/// be read, and whose session is it.
/// </summary>
public sealed record ResumeDecision(
    ResumeOutcome Outcome,
    SessionCapture? Capture,
    SnapshotInfo? Source,
    Error? Reason);

/// <summary>
/// Reads the saves at startup and says what to do, without touching anything. The
/// decision is taken here rather than in the host so that every refusal can be
/// tested: a broken newest save, a capture that cannot be read, a session that was
/// stopped rather than paused.
/// </summary>
/// <remarks>
/// A save that cannot be used never makes the decision fall back to an older one.
/// Resuming from a save the player does not expect is losing progress quietly,
/// which is worse than starting fresh and saying so.
/// </remarks>
public static class SessionResume
{
    public static ValueTask<ResumeDecision> DecideAsync(
        SqliteSessionSnapshotStore store,
        CancellationToken cancellationToken = default)
        => DecideAsync(store, expectedContentVersions: null,
            cancellationToken: cancellationToken);

    /// <summary>
    /// Reads the saves and, when expected versions are supplied, refuses a capture
    /// whose declared content versions differ from the current catalog. A legacy
    /// capture without the optional field remains readable; the host can report
    /// that limitation explicitly.
    /// </summary>
    public static async ValueTask<ResumeDecision> DecideAsync(
        SqliteSessionSnapshotStore store,
        IReadOnlyDictionary<ContentId, int>? expectedContentVersions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);

        var listed = await store.ListAsync(cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (listed.IsFailure)
            return Refused(listed.Error);

        if (listed.Value.Count == 0)
            return new ResumeDecision(ResumeOutcome.Fresh, null, null, null);

        // The store lists from the newest to the oldest, so the first one is the
        // save a player would expect to find.
        var newest = listed.Value[0];

        // Reading a snapshot as a capture is the loader's job (SES-015), including
        // its refusals: version, payload, mismatch. Asking it here means one place
        // decides what a readable save is, instead of two that could drift.
        var loader = new SqliteSessionLoader(store);
        var capture = await loader.LoadLatestAsync(newest.SessionId, cancellationToken)
            .ConfigureAwait(false);
        if (capture.IsFailure)
            return Refused(capture.Error, newest);

        var checkedCapture = Check(capture.Value)
            ?? CheckContentVersions(capture.Value, expectedContentVersions);
        return checkedCapture is null
            ? new ResumeDecision(ResumeOutcome.Resumable, capture.Value, newest, null)
            : Refused(checkedCapture, newest);
    }

    /// <summary>
    /// What the payload parser accepts and the session would refuse a moment
    /// later. Only what is reachable lives here: the numbers a capture cannot
    /// carry (negative instant, negative tick index, zero step) are already
    /// refused by <see cref="SessionCapturePayload.FromJson"/>, and tested there.
    /// </summary>
    private static Error? Check(SessionCapture capture)
    {
        if (capture.SessionId.IsEmpty)
            return new Error("composition.capture_without_session",
                "The capture carries no session identifier.", ErrorSeverity.Error);

        // A capture taken while stopping is not a place to resume from: the
        // session accepts only Running or Paused.
        if (capture.State is not (SessionState.Running or SessionState.Paused))
            return new Error("session.invalid_capture",
                $"A capture taken in state '{capture.State}' cannot be resumed.",
                ErrorSeverity.Error);

        return null;
    }

    private static Error? CheckContentVersions(
        SessionCapture capture,
        IReadOnlyDictionary<ContentId, int>? expected)
    {
        if (expected is null || capture.ContentVersions is not { } actual)
            return null;

        if (actual.Count != expected.Count || actual.Any(pair =>
            !expected.TryGetValue(pair.Key, out var version) || version != pair.Value))
        {
            return new Error(
                "composition.content_version_mismatch",
                "The save and the current content catalog declare different versions.",
                ErrorSeverity.Error);
        }

        return null;
    }

    private static ResumeDecision Refused(Error? error, SnapshotInfo? source = null)
        => new(ResumeOutcome.Refused, null, source, error);
}
