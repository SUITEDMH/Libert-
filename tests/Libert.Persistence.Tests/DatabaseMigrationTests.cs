using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using static Libert.Persistence.Tests.TestDatabase;

namespace Libert.Persistence.Tests;

public sealed class DatabaseMigrationTests
{
    // Schema of the databases created by version 1. It must never change.
    private const string Version1Schema =
        """
        CREATE TABLE SessionSnapshots (
            SessionId TEXT NOT NULL PRIMARY KEY,
            FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
            SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
            SavedAtUtc TEXT NOT NULL,
            PayloadJson TEXT NOT NULL
        );
        PRAGMA user_version = 1;
        """;

    private static readonly SessionId FirstSession = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly SessionId SecondSession = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public async Task Initialize_CreatesTheCurrentSchemaAndCanBeRepeated()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        Assert.True((await store.InitializeAsync()).IsSuccess);
        await using var second = await database.OpenStoreAsync();

        Assert.Equal((long)SqliteSessionSnapshotStore.CurrentDatabaseVersion,
            database.Query("PRAGMA user_version;"));
        Assert.Equal("wal", database.Query("PRAGMA journal_mode;"));
    }

    [Fact]
    public async Task UnreadableFile_IsAnExplicitFailure()
    {
        await using var database = new TestDatabase();
        Directory.CreateDirectory(database.Folder);
        await File.WriteAllTextAsync(database.Path, new string('x', 5000));
        await using var damaged = new SqliteSessionSnapshotStore(database.Path);
        await using var folder = new SqliteSessionSnapshotStore(database.Folder);

        Assert.Equal("persistence.database_initialize_failed", (await damaged.InitializeAsync()).Error?.Code);
        Assert.Equal("persistence.database_initialize_failed", (await folder.InitializeAsync()).Error?.Code);
        Assert.Equal(new string('x', 5000), await File.ReadAllTextAsync(database.Path));
    }

    [Fact]
    public async Task Version1_KeepsItsSavesAsManualOnes()
    {
        await using var database = new TestDatabase();
        CreateVersion1(database);

        await using var store = await database.OpenStoreAsync(automaticSnapshotsToKeep: 1);
        for (var index = 0; index < 3; index++)
            Assert.True((await store.SaveAsync(CreateSnapshot(FirstSession, SnapshotKind.Automatic))).IsSuccess);

        var migrated = Assert.Single((await store.ListAsync(FirstSession)).Value,
            info => info.Kind == SnapshotKind.Manual);
        var loaded = (await store.LoadAsync(migrated.Id)).Value;
        Assert.Equal("""{"revision":1}""", loaded?.PayloadJson);
        Assert.Equal(900, loaded?.SimulationInstant.Ticks);
        Assert.Equal(DateTimeOffset.Parse("2026-12-20T10:00:00Z"), loaded?.SavedAtUtc);
        Assert.Equal("""{"revision":2}""", (await store.LoadLatestAsync(SecondSession)).Value?.PayloadJson);
        Assert.Equal((long)SqliteSessionSnapshotStore.CurrentDatabaseVersion,
            database.Query("PRAGMA user_version;"));

        // Rows written before the metadata columns exist get the documented migration values.
        Assert.Equal("unknown", loaded?.GameVersion);
        Assert.Null(loaded?.UniverseContext);
        Assert.Equal(SessionSnapshot.IntegrityStatusLegacy, loaded?.IntegrityStatus);
    }

    // Schema of the databases created by version 2. It must never change.
    private const string Version2Schema =
        """
        CREATE TABLE SessionSnapshots (
            Sequence INTEGER PRIMARY KEY,
            SnapshotId TEXT NOT NULL UNIQUE,
            SessionId TEXT NOT NULL,
            Kind TEXT NOT NULL,
            FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
            SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
            SavedAtUtc TEXT NOT NULL,
            PayloadJson TEXT NOT NULL
        );
        PRAGMA user_version = 2;
        """;

    [Fact]
    public async Task Version2_GetsTheMetadataColumnsWithDocumentedDefaults()
    {
        await using var database = new TestDatabase();
        database.Query(Version2Schema + """
            INSERT INTO SessionSnapshots
                (SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc, PayloadJson)
            VALUES
                ('33333333-3333-3333-3333-333333333333',
                 '11111111-1111-1111-1111-111111111111',
                 'Manual', 1, 42, '2026-12-22T00:00:00Z', '{"revision":1}');
            """);

        await using var store = await database.OpenStoreAsync();

        Assert.Equal((long)SqliteSessionSnapshotStore.CurrentDatabaseVersion,
            database.Query("PRAGMA user_version;"));
        var loaded = (await store.LoadAsync(
            new SnapshotId(Guid.Parse("33333333-3333-3333-3333-333333333333")))).Value;
        Assert.Equal("""{"revision":1}""", loaded?.PayloadJson);
        Assert.Equal("unknown", loaded?.GameVersion);
        Assert.Null(loaded?.UniverseContext);
        Assert.Equal(SessionSnapshot.IntegrityStatusLegacy, loaded?.IntegrityStatus);
    }

    // Schema of the databases created by version 3. It must never change.
    private const string Version3Schema =
        """
        CREATE TABLE SessionSnapshots (
            Sequence INTEGER PRIMARY KEY,
            SnapshotId TEXT NOT NULL UNIQUE,
            SessionId TEXT NOT NULL,
            Kind TEXT NOT NULL,
            FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
            SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
            SavedAtUtc TEXT NOT NULL,
            PayloadJson TEXT NOT NULL,
            GameVersion TEXT NOT NULL DEFAULT 'unknown',
            UniverseContext TEXT,
            IntegrityStatus TEXT NOT NULL DEFAULT 'legacy'
        );
        PRAGMA user_version = 3;
        """;

    [Fact]
    public async Task Version3_MigratesToTheDefaultSlotWithoutChangingTheSave()
    {
        await using var database = new TestDatabase();
        database.Query(Version3Schema + """
            INSERT INTO SessionSnapshots
                (SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc,
                 PayloadJson, GameVersion, UniverseContext, IntegrityStatus)
            VALUES
                ('44444444-4444-4444-4444-444444444444',
                 '11111111-1111-1111-1111-111111111111',
                 'Manual', 1, 42, '2026-12-23T00:00:00Z', '{"revision":3}',
                 'test', 'era.test', 'complete');
            """);

        await using var store = await database.OpenStoreAsync();

        Assert.Equal((long)SqliteSessionSnapshotStore.CurrentDatabaseVersion,
            database.Query("PRAGMA user_version;"));
        var loaded = (await store.LoadAsync(
            new SnapshotId(Guid.Parse("44444444-4444-4444-4444-444444444444")))).Value;
        Assert.Equal(SaveSlotId.Default, loaded?.SlotId);
        Assert.Equal("""{"revision":3}""", loaded?.PayloadJson);
        Assert.Equal("era.test", loaded?.UniverseContext);
        Assert.Equal(SessionSnapshot.IntegrityStatusComplete, loaded?.IntegrityStatus);
        Assert.Null(loaded?.Name);
        Assert.Equal(SaveSlotId.Default,
            Assert.Single((await store.ListAsync(FirstSession)).Value).SlotId);
        Assert.Null(Assert.Single((await store.ListAsync(FirstSession)).Value).Name);
    }

    // Schema of the databases created by version 4. It must never change.
    private const string Version4Schema =
        """
        CREATE TABLE SessionSnapshots (
            Sequence INTEGER PRIMARY KEY,
            SnapshotId TEXT NOT NULL UNIQUE,
            SessionId TEXT NOT NULL,
            Kind TEXT NOT NULL,
            FormatVersion INTEGER NOT NULL CHECK (FormatVersion > 0),
            SimulationTicks INTEGER NOT NULL CHECK (SimulationTicks >= 0),
            SavedAtUtc TEXT NOT NULL,
            PayloadJson TEXT NOT NULL,
            GameVersion TEXT NOT NULL DEFAULT 'unknown',
            UniverseContext TEXT,
            IntegrityStatus TEXT NOT NULL DEFAULT 'legacy',
            SlotId TEXT NOT NULL DEFAULT 'default'
        );
        PRAGMA user_version = 4;
        """;

    [Fact]
    public async Task Version4_AddsANullNameWithoutChangingTheSlotOrPayload()
    {
        await using var database = new TestDatabase();
        var slot = SaveSlotId.Parse("slot-b");
        database.Query(Version4Schema + """
            INSERT INTO SessionSnapshots
                (SnapshotId, SessionId, Kind, FormatVersion, SimulationTicks, SavedAtUtc,
                 PayloadJson, GameVersion, UniverseContext, IntegrityStatus, SlotId)
            VALUES
                ('55555555-5555-5555-5555-555555555555',
                 '11111111-1111-1111-1111-111111111111',
                 'Manual', 1, 42, '2026-12-24T00:00:00Z', '{"revision":4}',
                 'test', 'era.test', 'complete', 'slot-b');
            """);

        await using var store = await database.OpenStoreAsync();

        Assert.Equal((long)SqliteSessionSnapshotStore.CurrentDatabaseVersion,
            database.Query("PRAGMA user_version;"));
        var loaded = (await store.LoadAsync(
            new SnapshotId(Guid.Parse("55555555-5555-5555-5555-555555555555")), slot)).Value;
        Assert.Equal(slot, loaded?.SlotId);
        Assert.Null(loaded?.Name);
        Assert.Equal("""{"revision":4}""", loaded?.PayloadJson);
        Assert.Null((await store.LoadAsync(
            new SnapshotId(Guid.Parse("55555555-5555-5555-5555-555555555555")),
            SaveSlotId.Default)).Value);
        Assert.Null(Assert.Single((await store.ListAsync(slot)).Value).Name);
    }

    [Fact]
    public async Task FailedMigration_LeavesTheOldDatabaseAsItWas()
    {
        await using var database = new TestDatabase();
        CreateVersion1(database);
        database.Query("CREATE TABLE SessionSnapshotsV1 (Unexpected TEXT);");

        await using var store = new SqliteSessionSnapshotStore(database.Path);
        var result = await store.InitializeAsync();

        Assert.Equal("persistence.database_initialize_failed", result.Error?.Code);
        Assert.Equal(1L, database.Query("PRAGMA user_version;"));
        Assert.Equal("""{"revision":1}""", database.Query(
            "SELECT PayloadJson FROM SessionSnapshots WHERE SessionId = $id;",
            ("$id", FirstSession.Value.ToString("D"))));

        // Once the obstacle is removed, the same database can be migrated.
        database.Query("DROP TABLE SessionSnapshotsV1;");
        var retried = await store.InitializeAsync();
        Assert.True(retried.IsSuccess, retried.Error?.Message);
        Assert.Equal(2, (await store.ListAsync()).Value.Count);
    }

    [Fact]
    public async Task CurrentSchemaWithMissingRequiredColumn_IsRefusedBeforeInitialization()
    {
        await using var database = new TestDatabase();
        await using var backup = new TestDatabase();
        var saved = TestDatabase.CreateSnapshot();
        await using (var initialStore = await database.OpenStoreAsync())
        {
            Assert.True((await initialStore.SaveAsync(saved)).IsSuccess);
            Assert.True((await initialStore.BackupAsync(backup.Path)).IsSuccess);
        }
        database.Query("ALTER TABLE SessionSnapshots DROP COLUMN SaveName;");
        var before = await File.ReadAllBytesAsync(database.Path);

        await using var store = new SqliteSessionSnapshotStore(database.Path);
        var result = await store.InitializeAsync();

        Assert.Equal("persistence.database_initialize_failed", result.Error?.Code);
        Assert.Equal(before, await File.ReadAllBytesAsync(database.Path));
        Assert.Equal(5L, database.Query("PRAGMA user_version;"));

        var recovery = await store.RecoverAsync(backup.Path);
        Assert.True(recovery.IsSuccess, recovery.Error?.Message);
        Assert.Equal(saved.Id, (await store.LoadAsync(saved.Id)).Value?.Id);
    }

    [Fact]
    public async Task NewerDatabase_IsRefusedWithoutBeingModified()
    {
        await using var database = new TestDatabase();
        database.Query("CREATE TABLE Future (Id INTEGER); PRAGMA user_version = 999;");
        var before = await File.ReadAllBytesAsync(database.Path);

        await using (var store = new SqliteSessionSnapshotStore(database.Path))
        {
            var result = await store.InitializeAsync();
            Assert.Equal("persistence.database_version_newer", result.Error?.Code);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(database.Path));
        Assert.Equal([database.Path], Directory.GetFiles(database.Folder));
    }

    [Fact]
    public async Task SimultaneousOpenings_OfANewDatabaseAllSucceed()
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await using var database = new TestDatabase();
            using var start = new Barrier(4);
            var openings = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(async () =>
            {
                await using var store = new SqliteSessionSnapshotStore(database.Path);
                start.SignalAndWait();
                return await store.InitializeAsync();
            }, TaskCreationOptions.LongRunning).Unwrap());

            Assert.All(await Task.WhenAll(openings),
                result => Assert.True(result.IsSuccess, result.Error?.Message));
        }
    }

    [Fact]
    public async Task Opening_WaitsForTheMigrationOfAnotherProgramAndKeepsIt()
    {
        await using var model = new TestDatabase();
        await using (await model.OpenStoreAsync())
        {
        }

        var schema = (string)model.Query(
            "SELECT sql FROM sqlite_schema WHERE type = 'table' AND name = 'SessionSnapshots';")!;
        await using var database = new TestDatabase();
        await using var store = new SqliteSessionSnapshotStore(database.Path);
        using var otherProgram = database.Connect();
        using var transaction = otherProgram.BeginTransaction();
        using var command = otherProgram.CreateCommand();
        command.CommandText = $"{schema}; PRAGMA user_version = {SqliteSessionSnapshotStore.CurrentDatabaseVersion};";
        command.ExecuteNonQuery();

        // Long enough for the store to see an empty database and wait for the lock.
        var opening = store.InitializeAsync().AsTask();
        await Task.Delay(300);
        Assert.False(opening.IsCompleted);
        transaction.Commit();

        var result = await opening;
        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    private static void CreateVersion1(TestDatabase database)
    {
        database.Query(Version1Schema);
        database.Query(
            """
            INSERT INTO SessionSnapshots VALUES ($first, 1, 900, '2026-12-20T10:00:00.0000000+00:00', '{"revision":1}');
            INSERT INTO SessionSnapshots VALUES ($second, 1, 50, '2026-12-19T10:00:00.0000000+00:00', '{"revision":2}');
            """,
            ("$first", FirstSession.Value.ToString("D")),
            ("$second", SecondSession.Value.ToString("D")));
    }
}
