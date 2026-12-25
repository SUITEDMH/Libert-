using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Xunit;

namespace Libert.Persistence.Tests;

/// <summary>
/// Sixth robustness wave, retention angle. What is attacked here is not "does it
/// prune" but "what does it refuse to prune": a decisive save at a decisive
/// moment, a session that shares nothing with another one, and a clock that goes
/// backwards between two writes. The rule under test is that the write order
/// decides, never the timestamp.
/// </summary>
public sealed class RetentionAdversarialTests
{
    private static SessionSnapshot Automatic(SessionId session, int instant = 100)
        => TestDatabase.CreateSnapshot(sessionId: session,
            kind: SnapshotKind.Automatic, instant: instant,
            payloadJson: $"{{\"entities\":[],\"at\":{instant}}}");

    private static SessionSnapshot Decisive(SessionId session, int instant = 100)
        => TestDatabase.CreateSnapshot(sessionId: session,
            kind: SnapshotKind.Decisive, instant: instant,
            payloadJson: $"{{\"entities\":[],\"decisive\":{instant}}}");

    /// <summary>
    /// A decisive save is written because something happened that must not be
    /// lost. Retention set to one, five automatics after it: it must still be
    /// there, and it must still load.
    /// </summary>
    [Fact]
    public async Task ADecisiveSave_OutlivesEveryAutomaticOne()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);

        var session = SessionId.New();
        var decisive = Decisive(session);
        Assert.True((await store.SaveAsync(decisive)).IsSuccess);

        for (var index = 0; index < 5; index++)
            Assert.True((await store.SaveAsync(Automatic(session, 200 + index))).IsSuccess);

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);

        var ids = listed.Value.Select(info => info.Id).ToList();
        Assert.Contains(decisive.Id, ids);
        Assert.Equal(2, ids.Count);

        var reloaded = await store.LoadAsync(decisive.Id);
        Assert.True(reloaded.IsSuccess, reloaded.Error?.Message);
        Assert.Equal(SnapshotKind.Decisive, reloaded.Value!.Kind);
    }

    /// <summary>
    /// Writing a decisive save is not an automatic save: it must not prune the
    /// automatics on its way through. Otherwise a decisive moment would quietly
    /// wipe the resume points.
    /// </summary>
    [Fact]
    public async Task ADecisiveSave_DoesNotPruneTheAutomatics()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 3);

        var session = SessionId.New();
        for (var index = 0; index < 3; index++)
            Assert.True((await store.SaveAsync(Automatic(session, 300 + index))).IsSuccess);

        Assert.True((await store.SaveAsync(Decisive(session, 310))).IsSuccess);

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(3, listed.Value.Count(info => info.Kind == SnapshotKind.Automatic));
        Assert.Equal(1, listed.Value.Count(info => info.Kind == SnapshotKind.Decisive));
    }

    /// <summary>
    /// Three sessions written round by round: each one keeps its own automatics
    /// and never counts the others' ones against its budget.
    /// </summary>
    [Fact]
    public async Task Retention_CountsPerSessionEvenWhenWritesInterleave()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 2);

        var sessions = new[] { SessionId.New(), SessionId.New(), SessionId.New() };
        for (var round = 0; round < 4; round++)
        {
            foreach (var session in sessions)
                Assert.True((await store.SaveAsync(Automatic(session, 400 + round))).IsSuccess);
        }

        foreach (var session in sessions)
        {
            var listed = await store.ListAsync(session);
            Assert.True(listed.IsSuccess, listed.Error?.Message);
            Assert.Equal(2, listed.Value.Count);
            Assert.All(listed.Value, info => Assert.Equal(session, info.SessionId));
        }
    }

    /// <summary>
    /// One session pruning hard must not take another session's automatics with
    /// it, even when the other one is older and was written less often.
    /// </summary>
    [Fact]
    public async Task OneSessionsPruning_NeverTouchesAnother()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);

        var quiet = SessionId.New();
        var noisy = SessionId.New();

        var quietSave = Automatic(quiet, 500);
        Assert.True((await store.SaveAsync(quietSave)).IsSuccess);

        for (var index = 0; index < 6; index++)
            Assert.True((await store.SaveAsync(Automatic(noisy, 510 + index))).IsSuccess);

        var quietListed = await store.ListAsync(quiet);
        Assert.True(quietListed.IsSuccess);
        Assert.Single(quietListed.Value);
        Assert.Equal(quietSave.Id, quietListed.Value[0].Id);
    }

    /// <summary>
    /// The clock goes backwards between two writes, as it does after a timezone
    /// change or a dead battery. The write order must decide: the last save
    /// written is the one a resume takes, and the one retention keeps.
    /// </summary>
    [Fact]
    public async Task TheClockGoingBackwards_KeepsTheLastWrittenSave()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);

        var session = SessionId.New();
        var first = Automatic(session, 900);
        Assert.True((await store.SaveAsync(first)).IsSuccess);

        // Same moment far in the past, written last.
        var second = TestDatabase.CreateSnapshot(
            sessionId: session, kind: SnapshotKind.Automatic, instant: 100,
            payloadJson: """{"entities":[],"written":"last","clock":"back"}""");
        Assert.True((await store.SaveAsync(second)).IsSuccess);

        var latest = await store.LoadLatestAsync(session);
        Assert.True(latest.IsSuccess, latest.Error?.Message);
        Assert.Equal(second.Id, latest.Value!.Id);
        Assert.Equal(second.PayloadJson, latest.Value.PayloadJson);

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess);
        Assert.Single(listed.Value);
        Assert.Equal(second.Id, listed.Value[0].Id);

        // And the oldest one is really gone, not just hidden from the list.
        Assert.True((await store.LoadAsync(first.Id)).IsSuccess);
        Assert.Null((await store.LoadAsync(first.Id)).Value);
    }

    /// <summary>
    /// A session with nothing automatic in it: the pruning rule has nothing to
    /// apply, and nothing gets deleted by accident.
    /// </summary>
    [Fact]
    public async Task ASessionWithoutAutomaticSaves_IsLeftAloneByTheRule()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);

        var session = SessionId.New();
        for (var index = 0; index < 4; index++)
            Assert.True((await store.SaveAsync(Decisive(session, 600 + index))).IsSuccess);
        Assert.True((await store.SaveAsync(TestDatabase.CreateSnapshot(
            sessionId: session, kind: SnapshotKind.Manual, instant: 610))).IsSuccess);

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess);
        Assert.Equal(5, listed.Value.Count);
    }

    /// <summary>
    /// A save refused by the database must leave the kept saves exactly where they
    /// were: the pruning and the insert share one transaction, and a refusal is not
    /// half an operation.
    /// </summary>
    [Fact]
    public async Task ARefusedSave_DoesNotDisturbTheKeptSaves()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 2);

        var session = SessionId.New();
        var kept = new List<SessionSnapshot>();
        for (var index = 0; index < 2; index++)
        {
            var save = Automatic(session, 700 + index);
            Assert.True((await store.SaveAsync(save)).IsSuccess);
            kept.Add(save);
        }

        // Same identifier again: the store refuses, and the two kept saves stay.
        var duplicate = TestDatabase.CreateSnapshot(
            sessionId: session, kind: SnapshotKind.Automatic, instant: 750,
            id: kept[0].Id);
        Assert.True((await store.SaveAsync(duplicate)).IsFailure);

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(2, listed.Value.Count);

        var first = await store.LoadAsync(kept[0].Id);
        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.Equal(kept[0].PayloadJson, first.Value!.PayloadJson);
    }

    /// <summary>
    /// Two hundred automatics against a retention of one: the count is exact, the
    /// survivor is the last written, and the file is still a working database
    /// after the storm.
    /// </summary>
    [Fact]
    public async Task TwoHundredAutomatics_LeaveExactlyTheLastOne()
    {
        await using var database = new TestDatabase();
        var session = SessionId.New();
        SessionSnapshot last;
        await using (var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1))
        {
            last = Automatic(session, 999);
            for (var index = 0; index < 199; index++)
                Assert.True((await store.SaveAsync(Automatic(session, index))).IsSuccess);
            Assert.True((await store.SaveAsync(last)).IsSuccess);
        }

        await using var reopened = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);
        var listed = await reopened.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Single(listed.Value);
        Assert.Equal(last.Id, listed.Value[0].Id);

        // The database is still whole: a new session saves and reads back.
        var other = SessionId.New();
        var fresh = Automatic(other, 1);
        Assert.True((await reopened.SaveAsync(fresh)).IsSuccess);
        Assert.Equal(fresh.Id, (await reopened.LoadLatestAsync(other)).Value!.Id);
    }

    /// <summary>
    /// Two store instances on the same file, writing turn by turn: the rule is a
    /// property of the file, not of the instance that happens to hold it. Two
    /// automatics kept must mean two in the database, not two per instance.
    /// </summary>
    [Fact]
    public async Task TwoStoresOnOneFile_ShareTheSameRetention()
    {
        await using var database = new TestDatabase();
        await using var left = await database.OpenStoreAsync(automaticSnapshotsToKeep: 2);
        await using var right = await database.OpenStoreAsync(automaticSnapshotsToKeep: 2);

        var session = SessionId.New();
        for (var index = 0; index < 3; index++)
        {
            Assert.True((await left.SaveAsync(Automatic(session, 800 + index))).IsSuccess);
            Assert.True((await right.SaveAsync(Automatic(session, 810 + index))).IsSuccess);
        }

        var listed = await left.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(2, listed.Value.Count);

        var seenByRight = await right.ListAsync(session);
        Assert.True(seenByRight.IsSuccess);
        Assert.Equal(
            listed.Value.Select(info => info.Id).ToList(),
            seenByRight.Value.Select(info => info.Id).ToList());
    }

    /// <summary>
    /// Reopening with a smaller retention does not prune on the way in: the rule
    /// applies when something is written. Until then, a save someone asked to keep
    /// is still there, and nothing disappears just because a number changed.
    /// </summary>
    [Fact]
    public async Task ALowerRetention_AppliesOnTheNextWriteNotAtOpen()
    {
        await using var database = new TestDatabase();
        var session = SessionId.New();
        await using (var wide = await database.OpenStoreAsync(automaticSnapshotsToKeep: 5))
        {
            for (var index = 0; index < 4; index++)
                Assert.True((await wide.SaveAsync(Automatic(session, 900 + index))).IsSuccess);
        }

        await using var narrow = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);
        var before = await narrow.ListAsync(session);
        Assert.True(before.IsSuccess, before.Error?.Message);
        Assert.Equal(4, before.Value.Count);

        Assert.True((await narrow.SaveAsync(Automatic(session, 950))).IsSuccess);

        var after = await narrow.ListAsync(session);
        Assert.True(after.IsSuccess);
        Assert.Single(after.Value);
    }

    /// <summary>
    /// A decisive save and an automatic one sharing the same instant, retention of
    /// one: they are different kinds, so one does not count against the other.
    /// </summary>
    [Fact]
    public async Task ADecisiveAndAnAutomaticAtTheSameInstant_BothSurvive()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);

        var session = SessionId.New();
        var decisive = Decisive(session, 123456);
        var automatic = Automatic(session, 123456);
        Assert.True((await store.SaveAsync(decisive)).IsSuccess);
        Assert.True((await store.SaveAsync(automatic)).IsSuccess);

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(2, listed.Value.Count);
        Assert.Contains(listed.Value, info => info.Id == decisive.Id);
        Assert.Contains(listed.Value, info => info.Id == automatic.Id);
    }
}
