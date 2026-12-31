using System.Text.Json;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Libert.Persistence.Tests;

/// <summary>
/// Fifth robustness wave, brutal stop angle. The existing suite already covers a
/// cancelled save, an unreadable row and two saves at the same time. What follows
/// attacks what a crash really leaves behind: another program interrupted in the
/// middle of a transaction, a database cut in half, a file deleted or replaced
/// under the store, and a retention rule facing timestamps that cannot tell two
/// saves apart.
/// </summary>
public sealed class CrashResumeAdversarialTests
{
    /// <summary>
    /// A writer that dies before committing: its row sits in an open transaction.
    /// Readers must not see it, and the rollback must leave nothing behind.
    /// </summary>
    [Fact]
    public async Task AWriteInterruptedBeforeItsCommit_IsInvisibleAndLeavesNothing()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var saved = TestDatabase.CreateSnapshot();
        Assert.True((await store.SaveAsync(saved)).IsSuccess);

        using (var raw = database.Connect())
        using (var transaction = raw.BeginTransaction())
        {
            using var insert = raw.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                """
                INSERT INTO SessionSnapshots
                    (SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks,
                     SavedAtUtc, PayloadJson, GameVersion, UniverseContext, IntegrityStatus)
                VALUES
                    ($id, $session, 'automatic', 1, 99, '2026-01-01T00:00:00.0000000Z',
                     '{"entities":[]}', 'test', NULL, 'complete');
                """;
            insert.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
            insert.Parameters.AddWithValue("$session", saved.SessionId.Value.ToString("D"));
            Assert.Equal(1, insert.ExecuteNonQuery());

            // Still uncommitted: the reader must not see the half-written save.
            var listed = await store.ListAsync(saved.SessionId);
            Assert.True(listed.IsSuccess, listed.Error?.Message);
            Assert.Single(listed.Value);

            var latest = await store.LoadLatestAsync(saved.SessionId);
            Assert.True(latest.IsSuccess, latest.Error?.Message);
            Assert.Equal(saved.Id, latest.Value!.Id);

            transaction.Rollback();
        }

        var afterCrash = await store.ListAsync(saved.SessionId);
        Assert.True(afterCrash.IsSuccess);
        Assert.Single(afterCrash.Value);
        Assert.Equal(saved.Id, (await store.LoadLatestAsync(saved.SessionId)).Value!.Id);
    }

    /// <summary>
    /// A database cut in half, as a crash during a write can leave it. Nothing may
    /// escape as an exception, and whatever the store answers must be honest: a
    /// clean failure, or a success that really holds the committed save.
    /// </summary>
    [Theory]
    [InlineData(2048)]
    [InlineData(4096)]
    [InlineData(-1)]
    public async Task ADatabaseCutInHalf_AnswersHonestlyInsteadOfThrowing(int keepBytes)
    {
        await using var database = new TestDatabase();
        var saved = TestDatabase.CreateSnapshot();
        await using (var store = await database.OpenStoreAsync())
            Assert.True((await store.SaveAsync(saved)).IsSuccess);

        var cut = Path.Combine(database.Folder, $"cut-{Math.Abs(keepBytes)}.db");
        File.Copy(database.Path, cut, overwrite: true);
        var length = new FileInfo(cut).Length;
        var keep = keepBytes < 0 ? Math.Max(1, length / 2) : Math.Min(keepBytes, length);
        using (var stream = new FileStream(cut, FileMode.Open, FileAccess.Write))
            stream.SetLength(keep);

        await using var broken = new SqliteSessionSnapshotStore(cut);
        var initialized = await broken.InitializeAsync();
        if (initialized.IsFailure)
        {
            Assert.False(string.IsNullOrWhiteSpace(initialized.Error?.Code));
            return;
        }

        var loaded = await broken.LoadAsync(saved.Id);
        if (loaded.IsSuccess && loaded.Value is not null)
        {
            // If it reads something, it must be the save that was committed.
            Assert.Equal(saved.Id, loaded.Value.Id);
            Assert.Equal(saved.PayloadJson, loaded.Value.PayloadJson);
        }
        else
        {
            Assert.NotNull(loaded.Error?.Code);
        }
    }

    /// <summary>
    /// The file disappears under the store, as a crash of the disk or a user
    /// cleaning the folder would do. The next call must answer, not throw.
    /// </summary>
    [Fact]
    public async Task ADatabaseDeletedUnderTheStore_AnswersInsteadOfThrowing()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await store.SaveAsync(TestDatabase.CreateSnapshot())).IsSuccess);

        File.Delete(database.Path);
        foreach (var sidecar in Directory.GetFiles(database.Folder, "session.db-*"))
            File.Delete(sidecar);

        var listed = await store.ListAsync();
        var saved = await store.SaveAsync(TestDatabase.CreateSnapshot());

        // Either it rebuilt what it needs or it refused: both are answers, neither
        // is an exception thrown at the caller.
        Assert.True(listed.IsSuccess || listed.IsFailure);
        Assert.True(saved.IsSuccess || saved.IsFailure);
        if (saved.IsSuccess)
        {
            var reloaded = await store.ListAsync();
            Assert.True(reloaded.IsSuccess, reloaded.Error?.Message);
        }
    }

    /// <summary>
    /// The path becomes a folder: the most hostile state a file system can put in
    /// front of the store. It must refuse, not throw.
    /// </summary>
    [Fact]
    public async Task AFolderWhereTheDatabaseShouldBe_IsRefused()
    {
        await using var database = new TestDatabase();
        await using (var store = await database.OpenStoreAsync())
            Assert.True((await store.SaveAsync(TestDatabase.CreateSnapshot())).IsSuccess);

        File.Delete(database.Path);
        Directory.CreateDirectory(database.Path);

        await using var broken = new SqliteSessionSnapshotStore(database.Path);
        var initialized = await broken.InitializeAsync();

        Assert.True(initialized.IsFailure);
        Assert.False(string.IsNullOrWhiteSpace(initialized.Error?.Code));
    }

    /// <summary>
    /// Five automatic saves sharing one timestamp, retention set to two. Timestamps
    /// cannot tell them apart, so the order has to come from the write sequence:
    /// exactly two must survive, and they must be the two last written.
    /// </summary>
    [Fact]
    public async Task AutomaticSavesAtTheSameInstant_KeepTheTwoLastWritten()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 2);

        var session = SessionId.New();
        var saved = new List<SessionSnapshot>();
        for (var index = 0; index < 5; index++)
        {
            var snapshot = TestDatabase.CreateSnapshot(
                sessionId: session, kind: SnapshotKind.Automatic,
                instant: 1000, payloadJson: $"{{\"entities\":[],\"turn\":{index}}}");
            Assert.True((await store.SaveAsync(snapshot)).IsSuccess);
            saved.Add(snapshot);
        }

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);
        Assert.Equal(2, listed.Value.Count);

        var ids = listed.Value.Select(info => info.Id).ToHashSet();
        Assert.Contains(saved[3].Id, ids);
        Assert.Contains(saved[4].Id, ids);
        Assert.DoesNotContain(saved[0].Id, ids);
    }

    /// <summary>
    /// Manual saves interleaved with automatic ones: the automatic retention prunes
    /// its own, and must not touch a save someone asked for by hand.
    /// </summary>
    [Fact]
    public async Task AutomaticRetention_NeverPrunesAManualSave()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);

        var session = SessionId.New();
        var manual = TestDatabase.CreateSnapshot(
            sessionId: session, kind: SnapshotKind.Manual, instant: 10);
        Assert.True((await store.SaveAsync(manual)).IsSuccess);

        for (var index = 0; index < 4; index++)
        {
            var automatic = TestDatabase.CreateSnapshot(
                sessionId: session, kind: SnapshotKind.Automatic, instant: 20 + index);
            Assert.True((await store.SaveAsync(automatic)).IsSuccess);
        }

        var listed = await store.ListAsync(session);
        Assert.True(listed.IsSuccess, listed.Error?.Message);
        var ids = listed.Value.Select(info => info.Id).ToList();
        Assert.Contains(manual.Id, ids);
        Assert.Equal(2, ids.Count);
    }

    /// <summary>
    /// A refusal must not leave the store stuck: after a row is broken, read back
    /// as a failure, then repaired, the same open store must load again.
    /// </summary>
    [Fact]
    public async Task ARefusedLoad_DoesNotLeaveTheStoreStuck()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = TestDatabase.CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        database.Query("UPDATE SessionSnapshots SET Kind = 'Unknown';");
        var broken = await store.LoadAsync(snapshot.Id);
        Assert.True(broken.IsFailure);

        database.Query("UPDATE SessionSnapshots SET Kind = 'Manual';");
        var repaired = await store.LoadAsync(snapshot.Id);
        Assert.True(repaired.IsSuccess, repaired.Error?.Message);
        Assert.Equal(snapshot.Id, repaired.Value!.Id);

        // And a new save still works after the refusal.
        var next = TestDatabase.CreateSnapshot(sessionId: snapshot.SessionId, instant: 999);
        Assert.True((await store.SaveAsync(next)).IsSuccess);
    }

    /// <summary>
    /// A null payload, as a crash during the write of the column could leave it:
    /// it cannot exist. The schema says NOT NULL, so the database refuses the row
    /// rather than the store having to read around it, and the save stays intact.
    /// </summary>
    [Fact]
    public async Task ANullPayload_CannotEvenReachTheFile()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = TestDatabase.CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        var refused = Record.Exception(
            () => database.Query("UPDATE SessionSnapshots SET PayloadJson = NULL;"));
        Assert.IsType<SqliteException>(refused);

        var loaded = await store.LoadAsync(snapshot.Id);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        Assert.Equal(snapshot.PayloadJson, loaded.Value!.PayloadJson);
    }

    /// <summary>
    /// A payload that is valid JSON but not an object, injected straight into the
    /// file. Whatever the store answers, it must not hand back something the
    /// restore would then blow up on without a word.
    /// </summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{ broken")]
    [InlineData("")]
    public async Task APayloadThatIsNotAnObject_IsEitherRefusedOrCarriedFaithfully(
        string payload)
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = TestDatabase.CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        using (var raw = database.Connect())
        using (var update = raw.CreateCommand())
        {
            update.CommandText = "UPDATE SessionSnapshots SET PayloadJson = $payload;";
            update.Parameters.AddWithValue("$payload", payload);
            Assert.Equal(1, update.ExecuteNonQuery());
        }

        var loaded = await store.LoadAsync(snapshot.Id);
        if (loaded.IsSuccess && loaded.Value is not null)
        {
            // Carried faithfully: the text is what the file holds, and the refusal
            // belongs to the restore, which is allowed to say so in its own words.
            Assert.Equal(payload, loaded.Value.PayloadJson);
            if (payload.StartsWith('{') || payload.StartsWith('['))
            {
                var throws = Record.Exception(() => JsonDocument.Parse(loaded.Value.PayloadJson));
                Assert.True(payload is not "{ broken", throws?.Message);
            }
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(loaded.Error?.Code));
        }
    }

    [Fact]
    public async Task Initialize_RefusesCorruptedDataPagesInsteadOfAcceptingThem()
    {
        await using var database = new TestDatabase();
        database.Query(
            """
            PRAGMA page_size=4096;
            PRAGMA journal_mode=DELETE;
            CREATE TABLE SessionSnapshots (
                Sequence INTEGER PRIMARY KEY,
                SnapshotId TEXT NOT NULL UNIQUE,
                SessionId TEXT NOT NULL,
                Kind TEXT NOT NULL,
                FormatVersion INTEGER NOT NULL,
                SimulationTicks INTEGER NOT NULL,
                SavedAtUtc TEXT NOT NULL,
                PayloadJson TEXT NOT NULL,
                GameVersion TEXT NOT NULL,
                UniverseContext TEXT,
                IntegrityStatus TEXT NOT NULL,
                SlotId TEXT NOT NULL
            );
            PRAGMA user_version=4;
            INSERT INTO SessionSnapshots
                (Sequence, SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks,
                 SavedAtUtc, PayloadJson, GameVersion, UniverseContext, IntegrityStatus, SlotId)
            VALUES
                (1, '11111111-1111-1111-1111-000000000001',
                 '22222222-2222-2222-2222-222222222222', 'Manual', 1, 1,
                 '2026-01-01T00:00:00Z', '{"entities":[]}', 'test', NULL, 'complete', 'default');
            """);
        Assert.Equal("ok", database.Query("PRAGMA integrity_check;"));

        // The schema and header remain readable. Damage the B-tree page itself,
        // which a schema/version check and a WAL conversion do not detect.
        var rootPage = Convert.ToInt64(database.Query(
            "SELECT rootpage FROM sqlite_master WHERE type='table' AND name='SessionSnapshots';"));
        var pageSize = Convert.ToInt64(database.Query("PRAGMA page_size;"));
        var bytes = await File.ReadAllBytesAsync(database.Path);
        bytes[checked((int)((rootPage - 1) * pageSize))] = 0;
        await File.WriteAllBytesAsync(database.Path, bytes);

        await using var store = new SqliteSessionSnapshotStore(database.Path);
        var initialized = await store.InitializeAsync();

        Assert.True(initialized.IsFailure);
        Assert.Equal("persistence.database_initialize_failed", initialized.Error?.Code);
    }
}
