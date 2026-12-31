using System.Collections.Immutable;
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
            expectedUniverseContext: null, cancellationToken: cancellationToken);

    /// <summary>
    /// Reads the saves and, when expected versions are supplied, refuses changed
    /// versions or unknown ids. An older strict subset is additive content: it is
    /// resumable and its capture is completed with the current versions. A legacy
    /// capture without the optional field remains readable; the host can report
    /// that limitation explicitly.
    /// </summary>
    public static ValueTask<ResumeDecision> DecideAsync(
        SqliteSessionSnapshotStore store,
        IReadOnlyDictionary<ContentId, int>? expectedContentVersions,
        CancellationToken cancellationToken = default)
        => DecideAsync(store, expectedContentVersions,
            expectedUniverseContext: null, cancellationToken: cancellationToken);

    /// <summary>
    /// Also checks the snapshot's universe/era metadata when an expected context is
    /// supplied. A null context is the legacy case and remains readable here unless
    /// <paramref name="allowLegacyUniverseContext"/> is false, which the host uses
    /// when it cannot safely identify the era of an unlabelled save.
    /// </summary>
    public static ValueTask<ResumeDecision> DecideAsync(
        SqliteSessionSnapshotStore store,
        IReadOnlyDictionary<ContentId, int>? expectedContentVersions,
        string? expectedUniverseContext,
        bool allowLegacyUniverseContext = true,
        CancellationToken cancellationToken = default)
        => DecideCoreAsync(store, SaveSlotId.Default, expectedContentVersions,
            expectedUniverseContext, allowLegacyUniverseContext, cancellationToken);

    /// <summary>Decides a resume in one explicit save slot.</summary>
    public static ValueTask<ResumeDecision> DecideAsync(
        SqliteSessionSnapshotStore store,
        SaveSlotId slotId,
        CancellationToken cancellationToken = default)
        => DecideCoreAsync(store, slotId, null, null, true, cancellationToken);

    /// <summary>Decides a resume in one slot with content-version checks.</summary>
    public static ValueTask<ResumeDecision> DecideAsync(
        SqliteSessionSnapshotStore store,
        SaveSlotId slotId,
        IReadOnlyDictionary<ContentId, int>? expectedContentVersions,
        CancellationToken cancellationToken = default)
        => DecideCoreAsync(store, slotId, expectedContentVersions, null, true, cancellationToken);

    /// <summary>Decides a resume in one slot with content and universe checks.</summary>
    public static ValueTask<ResumeDecision> DecideAsync(
        SqliteSessionSnapshotStore store,
        SaveSlotId slotId,
        IReadOnlyDictionary<ContentId, int>? expectedContentVersions,
        string? expectedUniverseContext,
        bool allowLegacyUniverseContext = true,
        CancellationToken cancellationToken = default)
        => DecideCoreAsync(store, slotId, expectedContentVersions, expectedUniverseContext,
            allowLegacyUniverseContext, cancellationToken);

    private static async ValueTask<ResumeDecision> DecideCoreAsync(
        SqliteSessionSnapshotStore store,
        SaveSlotId slotId,
        IReadOnlyDictionary<ContentId, int>? expectedContentVersions,
        string? expectedUniverseContext,
        bool allowLegacyUniverseContext,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);

        var listed = await store.ListAsync(null, slotId, cancellationToken)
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
        // Read the exact row selected in this slot. A concurrent save cannot make
        // the Source and the capture come from different slots or sessions.
        var snapshot = await loader.LoadSnapshotAsync(
            newest.Id, slotId, cancellationToken).ConfigureAwait(false);
        if (snapshot.IsFailure)
            return Refused(snapshot.Error, newest);
        if (!HasSameResumeMetadata(newest, snapshot.Value))
        {
            return Refused(new Error(
                "composition.capture_mismatch",
                "The snapshot metadata changed while it was being read.",
                ErrorSeverity.Error), newest);
        }
        var capture = SqliteSessionCaptureWriter.ReadCapture(snapshot.Value);
        if (capture.IsFailure)
            return Refused(capture.Error, newest);

        var checkedCapture = Check(capture.Value)
            ?? CheckContentVersions(capture.Value, expectedContentVersions);
        var captureToResume = capture.Value;
        if (checkedCapture is null && expectedContentVersions is not null
            && capture.Value.ContentVersions is not null)
        {
            // An older catalog may be a strict subset of the current one. Keep
            // every old definition/version, then stamp the complete current set
            // on the capture so the next save does not fail its writer check.
            captureToResume = capture.Value with
            {
                ContentVersions = expectedContentVersions.ToImmutableDictionary(
                    pair => pair.Key, pair => pair.Value)
            };
        }
        if (checkedCapture is null && expectedUniverseContext is not null)
        {
            // Capture and metadata come from the same snapshot read, so a save
            // written between two reads cannot make the decision inconsistent.
            var actualContext = snapshot.Value.UniverseContext;
            if (actualContext is null && !allowLegacyUniverseContext)
            {
                checkedCapture = new Error(
                    "composition.universe_context_mismatch",
                    $"The legacy save has no universe context; '{expectedUniverseContext}' "
                    + "cannot be identified safely. Start a new game or choose the original era.",
                    ErrorSeverity.Error);
            }
            else if (actualContext is not null
                && !string.Equals(actualContext, expectedUniverseContext,
                    StringComparison.Ordinal))
            {
                checkedCapture = new Error(
                    "composition.universe_context_mismatch",
                    $"The save belongs to '{actualContext}', not '{expectedUniverseContext}'.",
                    ErrorSeverity.Error);
            }
        }

        return checkedCapture is null
            ? new ResumeDecision(ResumeOutcome.Resumable, captureToResume, newest, null)
            : Refused(checkedCapture, newest);
    }

    /// <summary>
    /// The list and the exact-row read must describe the same snapshot. This is
    /// deliberately internal so the composition tests can pin the comparison
    /// without exposing another public resume API.
    /// </summary>
    internal static bool HasSameResumeMetadata(
        SnapshotInfo expected, SessionSnapshot actual)
        => expected.Id == actual.Id
            && expected.SessionId == actual.SessionId
            && expected.Kind == actual.Kind
            && expected.FormatVersion == actual.FormatVersion
            && expected.SimulationInstant == actual.SimulationInstant
            && expected.SavedAtUtc == actual.SavedAtUtc
            && expected.SlotId == actual.SlotId
            && expected.Name == actual.Name;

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

        // Missing entries are additive content: the old capture remains readable
        // and is upgraded on resume. Changed versions and unknown ids remain a
        // hard refusal; a capture can never be resumed under a different catalog.
        if (actual.Count > expected.Count || actual.Any(pair =>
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
