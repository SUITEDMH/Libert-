using System.Diagnostics;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Persistence.Snapshots;
using Libert.Persistence.Sqlite;
using static Libert.Persistence.Tests.TestDatabase;

namespace Libert.Persistence.Tests;

public sealed class StoreConcurrencyTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task ConcurrentSaves_AreAllKept()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var session = SessionId.New();
        using var start = new Barrier(8);

        var saves = Enumerable.Range(0, 8).Select(index => Task.Factory.StartNew(() =>
        {
            start.SignalAndWait();
            return store.SaveAsync(CreateSnapshot(session, instant: index)).AsTask();
        }, TaskCreationOptions.LongRunning).Unwrap());

        Assert.All(await Task.WhenAll(saves), result => Assert.True(result.IsSuccess));
        Assert.Equal(
            Enumerable.Range(0, 8).Select(index => (long)index),
            (await store.ListAsync(session)).Value.Select(info => info.SimulationInstant.Ticks).Order());
    }

    [Fact]
    public async Task Save_DoesNotBlockItsCallerWhileTheDatabaseIsBusy()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot();
        using var otherProgram = database.Connect();
        using var transaction = otherProgram.BeginTransaction();

        var clock = Stopwatch.StartNew();
        var save = store.SaveAsync(snapshot).AsTask();
        var returnedAfter = clock.Elapsed;

        Assert.False(save.IsCompleted);
        Assert.True(returnedAfter < TimeSpan.FromSeconds(1), $"Blocked for {returnedAfter}.");

        transaction.Rollback();
        Assert.True((await save.WaitAsync(Timeout)).IsSuccess);
        Assert.Equal(snapshot, (await store.LoadAsync(snapshot.Id)).Value);
    }

    [Fact]
    public async Task Cancellation_WritesNothing()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        using var cancellation = new CancellationTokenSource();
        Task save;
        using (var otherProgram = database.Connect())
        {
            using var transaction = otherProgram.BeginTransaction();
            save = store.SaveAsync(CreateSnapshot(), cancellation.Token).AsTask();

            // Long enough for the save to start and wait for the lock.
            await Task.Delay(300);
            await cancellation.CancelAsync();
            transaction.Rollback();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => save.WaitAsync(Timeout));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await store.SaveAsync(CreateSnapshot(), cancellation.Token));

        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task Close_FinishesTheSavesInProgressAndRefusesTheNextOnes()
    {
        await using var database = new TestDatabase();
        var store = await database.OpenStoreAsync();
        var session = SessionId.New();

        var saves = Enumerable.Range(0, 5)
            .Select(index => store.SaveAsync(CreateSnapshot(session, instant: index)).AsTask())
            .ToArray();
        await store.DisposeAsync().AsTask().WaitAsync(Timeout);
        var results = await Task.WhenAll(saves).WaitAsync(Timeout);

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error?.Message));
        Assert.Equal("persistence.store_closed", (await store.SaveAsync(CreateSnapshot())).Error?.Code);
        Assert.Equal("persistence.store_closed", (await store.InitializeAsync()).Error?.Code);
        await store.DisposeAsync();
        await using var reopened = await database.OpenStoreAsync();
        Assert.Equal(5, (await reopened.ListAsync(session)).Value.Count);
    }

    [Fact]
    public async Task CloseDuringManySaves_NeverHangsAndLosesNoConfirmedSave()
    {
        await using var database = new TestDatabase();
        var store = await database.OpenStoreAsync();
        var session = SessionId.New();
        using var start = new Barrier(9);

        var saves = Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(async () =>
        {
            start.SignalAndWait();
            var results = new List<Result>();
            for (var index = 0; index < 10; index++)
                results.Add(await store.SaveAsync(CreateSnapshot(session)));
            return results;
        }, TaskCreationOptions.LongRunning).Unwrap()).ToArray();
        start.SignalAndWait();
        await store.DisposeAsync().AsTask().WaitAsync(Timeout);

        var results = (await Task.WhenAll(saves).WaitAsync(Timeout)).SelectMany(result => result).ToArray();

        Assert.All(results.Where(result => result.IsFailure),
            result => Assert.Equal("persistence.store_closed", result.Error?.Code));
        await using var reopened = await database.OpenStoreAsync();
        Assert.Equal(results.Count(result => result.IsSuccess), (await reopened.ListAsync(session)).Value.Count);
    }

    [Fact]
    public async Task AfterEachSave_TheDatabaseIsOneCompleteFileThatCanBeMoved()
    {
        await using var database = new TestDatabase();
        await using var copy = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var snapshot = CreateSnapshot();
        Assert.True((await store.SaveAsync(snapshot)).IsSuccess);

        // On Windows, a file cannot be moved while it is open.
        Assert.Equal([database.Path], Directory.GetFiles(database.Folder));
        Directory.CreateDirectory(copy.Folder);
        File.Move(database.Path, copy.Path);

        await using var moved = await copy.OpenStoreAsync();
        Assert.Equal(snapshot, (await moved.LoadAsync(snapshot.Id)).Value);
    }
}

/// <summary>In its own class, to run beside the others because it waits for five seconds.</summary>
public sealed class LockedDatabaseTests
{
    [Fact]
    public async Task Save_GivesUpAfterFiveSecondsWhenAnotherProgramKeepsTheDatabase()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        using var otherProgram = database.Connect();
        using var transaction = otherProgram.BeginTransaction();

        var clock = Stopwatch.StartNew();
        var result = await store.SaveAsync(CreateSnapshot());

        Assert.Equal("persistence.snapshot_save_failed", result.Error?.Code);
        Assert.InRange(clock.Elapsed.TotalSeconds, 4, 15);
    }
}
