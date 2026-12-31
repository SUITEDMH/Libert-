using System.Collections.Immutable;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class SessionRestoreRoundTripTests
{
    [Fact]
    public async Task SaveStopRestoreResume_RoundTripsThroughSqlite()
    {
        await using var database = new TestDatabase();
        SessionCapture capture;

        // Play, save and stop the first session; its store closes with it.
        await using (var store = await database.OpenStoreAsync())
        {
            var writer = new SqliteSessionCaptureWriter(store);
            var system = new CounterSystem();
            var scheduler = new SimulationScheduler();
            Assert.True(scheduler.Register(system).IsSuccess);
            var session = new SessionCoordinator(SessionId.New(), scheduler,
                timeSource: new FrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
                saveOptions: new SessionSaveOptions(writer, automaticInterval: null));
            Assert.True((await session.InitializeAsync()).IsSuccess);
            Assert.True(session.Update(TimeSpan.FromSeconds(2.5)).IsSuccess);
            Assert.Equal(2, system.Count);
            Assert.True((await session.SaveAsync()).IsSuccess);

            var saved = await store.LoadLatestAsync(session.Id);
            Assert.True(saved.IsSuccess);
            capture = SqliteSessionCaptureWriter.ReadCapture(saved.Value!).Value;
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        // Restore in a brand-new session, from a brand-new store on the same file.
        await using var reopened = await database.OpenStoreAsync();
        var loaded = await reopened.LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess);
        var restoredCapture = SqliteSessionCaptureWriter.ReadCapture(loaded.Value!).Value;
        Assert.Equal(
            capture with { Systems = ImmutableArray<SystemStateCapture>.Empty },
            restoredCapture with { Systems = ImmutableArray<SystemStateCapture>.Empty });
        Assert.Equal(capture.Systems.ToArray(), restoredCapture.Systems.ToArray());

        var restoredSystem = new CounterSystem();
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredSystem).IsSuccess);
        var restored = new SessionCoordinator(restoredCapture.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(reopened), automaticInterval: null));
        Assert.True((await restored.InitializeRestoredAsync(restoredCapture)).IsSuccess);

        // The saved state is applied, and no time passed while the game was closed.
        Assert.Equal(SessionState.Running, restored.State);
        Assert.Equal(2, restoredSystem.Count);
        Assert.Equal(capture.Instant, restored.Clock.CurrentInstant);
        Assert.Equal(capture.LastCompletedTickIndex, restored.LastCompletedTickIndex);

        Assert.True(restored.Update(TimeSpan.FromSeconds(1)).IsSuccess);

        Assert.Equal(3, restoredSystem.Count);
        Assert.Equal(new SimulationInstant(3 * TimeSpan.TicksPerSecond),
            restored.Clock.CurrentInstant);
        Assert.Equal(2, restored.LastCompletedTickIndex);
    }

    [Fact]
    public async Task Restore_KeepsTheCharactersOfTheSession()
    {
        await using var database = new TestDatabase();
        SessionCapture capture;
        EntityId characterId;
        EntityId torId;

        // Create a character, save and stop the first session.
        await using (var store = await database.OpenStoreAsync())
        {
            var writer = new SqliteSessionCaptureWriter(store);
            var randomness = new SimulationRandomness(42);
            var entitySystem = NewEntitySystem(randomness);
            var scheduler = new SimulationScheduler();
            Assert.True(scheduler.Register(entitySystem).IsSuccess);
            var session = new SessionCoordinator(SessionId.New(), scheduler,
                timeSource: new FrozenTimeSource(),
                loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
                saveOptions: new SessionSaveOptions(writer, automaticInterval: null),
                randomness: randomness);
            Assert.True((await session.InitializeAsync()).IsSuccess);
            characterId = CharacterFactory.Create(entitySystem.Store, "Ayla",
                new SimulationInstant(5 * TimeSpan.TicksPerSecond)).Value;
            torId = CharacterFactory.Create(entitySystem.Store, "Tor",
                new SimulationInstant(6 * TimeSpan.TicksPerSecond)).Value;
            Assert.True(Relations.Add(entitySystem.Store, characterId, torId,
                RelationKind.Friend, 80).IsSuccess);
            Assert.True((await session.SaveAsync()).IsSuccess);

            var saved = await store.LoadLatestAsync(session.Id);
            Assert.True(saved.IsSuccess);
            capture = SqliteSessionCaptureWriter.ReadCapture(saved.Value!).Value;
            Assert.Contains(capture.Systems, entry =>
                entry.SystemId == ContentId.Parse("simulation.entities")
                && entry.State is not null);
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        // Restore in a brand-new session: the character is still there.
        await using var reopened = await database.OpenStoreAsync();
        var loaded = await reopened.LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess);
        var restoredCapture = SqliteSessionCaptureWriter.ReadCapture(loaded.Value!).Value;

        var restoredRandomness = new SimulationRandomness();
        var restoredEntitySystem = NewEntitySystem(restoredRandomness);
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredEntitySystem).IsSuccess);
        var restored = new SessionCoordinator(restoredCapture.SessionId, restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(reopened), automaticInterval: null),
            randomness: restoredRandomness);
        Assert.True((await restored.InitializeRestoredAsync(restoredCapture)).IsSuccess);

        Assert.Equal(SessionState.Running, restored.State);
        Assert.Equal(42ul, restoredRandomness.SessionSeed);
        Assert.Equal(2, restoredEntitySystem.Store.Count);
        var identity = restoredEntitySystem.Store
            .Get<CharacterIdentity>(characterId).Value;
        Assert.Equal("Ayla", identity.Name);
        Assert.Equal(new SimulationInstant(5 * TimeSpan.TicksPerSecond),
            identity.BornAt);
        Assert.Equal(VitalAttributes.MaxHealth,
            restoredEntitySystem.Store
                .Get<VitalAttributes>(characterId).Value.Health);
        var link = Assert.Single(
            Relations.Outgoing(restoredEntitySystem.Store, characterId).Value);
        Assert.Equal(torId, link.Other);
        Assert.Equal(RelationKind.Friend, link.Kind);
        Assert.Equal(80, link.Strength);
        Assert.True(Relations.AreRelated(
            restoredEntitySystem.Store, characterId, torId).Value);
        Assert.Equal("Tor", restoredEntitySystem.Store
            .Get<CharacterIdentity>(torId).Value.Name);

        // The restored character id would draw from the same sequence as the
        // source session: a second character lands where it would have.
        var sourceNext = NextIdAfterRestore();
        var restoredNext = restoredEntitySystem.Store.Create().Value;
        Assert.Equal(sourceNext, restoredNext);
    }

    /// <summary>The id a fresh source session would draw after its characters.</summary>
    private static EntityId NextIdAfterRestore()
    {
        var sourceRandomness = new SimulationRandomness(42);
        sourceRandomness.StartSession();
        var sourceStore = new EntityStore(
            sourceRandomness.CreateEntityIdFactory());
        _ = CharacterFactory.Create(sourceStore, "Ayla",
            new SimulationInstant(5 * TimeSpan.TicksPerSecond)).Value;
        _ = CharacterFactory.Create(sourceStore, "Tor",
            new SimulationInstant(6 * TimeSpan.TicksPerSecond)).Value;
        return sourceStore.Create().Value;
    }

    private static EntityStoreSystem NewEntitySystem(
        SimulationRandomness randomness)
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new CharacterIdentityCodec()).IsSuccess);
        Assert.True(codecs.Register(new VitalAttributesCodec()).IsSuccess);
        Assert.True(codecs.Register(new SocialRelationsCodec()).IsSuccess);
        return new EntityStoreSystem(
            new EntityStore(randomness.CreateEntityIdFactory()), codecs);
    }

    [Fact]
    public void Payload_RoundTripsTheStateOfTheSystems()
    {
        var capture = CaptureWith(
            new SystemStateCapture(ContentId.Parse("test.counter"), 2,
                "{\"count\":3}",
                new SimulationInstant(4 * TimeSpan.TicksPerSecond),
                new SimulationInstant(2 * TimeSpan.TicksPerSecond)),
            new SystemStateCapture(ContentId.Parse("test.plain"), 1, null, null, null));

        var restored = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(capture));

        Assert.True(restored.IsSuccess);
        Assert.Equal(
            capture with { Systems = ImmutableArray<SystemStateCapture>.Empty },
            restored.Value with { Systems = ImmutableArray<SystemStateCapture>.Empty });
        Assert.Equal(capture.Systems.ToArray(), restored.Value.Systems.ToArray());
    }

    [Fact]
    public void Payload_RejectsAnUnknownFieldOfASystem()
    {
        var payload = SessionCapturePayload.ToJson(CaptureWith(
                new SystemStateCapture(ContentId.Parse("test.counter"), 1, null, null, null)))
            .Replace("\"contractVersion\":1", "\"contractVersion\":1,\"bogus\":2");

        var result = SessionCapturePayload.FromJson(payload);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Theory]
    [InlineData("Active", "Disabled")]
    [InlineData("Faulted", "Active")]
    public void Payload_RejectsDuplicateLifecycleFields(string first, string second)
    {
        var system = new SystemStateCapture(
                ContentId.Parse("test.counter"), 1, null, null, null)
            { Lifecycle = Enum.Parse<SystemLifecycleState>(first) };
        var payload = SessionCapturePayload.ToJson(CaptureWith(system))
            .Replace($"\"lifecycle\":\"{first}\"",
                $"\"lifecycle\":\"{first}\",\"lifecycle\":\"{second}\"");

        var result = SessionCapturePayload.FromJson(payload);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void Payload_RejectsAnUnknownRandomnessField()
    {
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, [])
        };
        var payload = SessionCapturePayload.ToJson(capture).Replace(
            "\"randomness\":{\"sessionSeed\":42,\"streams\":[]}",
            "\"randomness\":{\"sessionSeed\":42,\"streams\":[],\"unexpected\":true}");

        var result = SessionCapturePayload.FromJson(payload);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void Payload_RejectsDuplicateRandomnessFields()
    {
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, [])
        };
        var payload = SessionCapturePayload.ToJson(capture).Replace(
            "\"sessionSeed\":42", "\"sessionSeed\":42,\"sessionSeed\":43");

        var result = SessionCapturePayload.FromJson(payload);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void Payload_RejectsTheSameSystemTwice()
    {
        var system = new SystemStateCapture(
            ContentId.Parse("test.counter"), 1, null, null, null);

        var result = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(CaptureWith(system, system)));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public void Payload_RoundTripsTheRandomness()
    {
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(
                42,
                [new RandomStateCapture(
                    ContentId.Parse("test.roll"),
                    SimulationRandomStream.AlgorithmName,
                    SimulationRandomStream.AlgorithmVersion,
                    1, 2, 3, 4)])
        };

        var restored = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(capture));

        Assert.True(restored.IsSuccess);
        Assert.Equal(capture.Randomness!.SessionSeed, restored.Value.Randomness!.SessionSeed);
        Assert.Equal(capture.Randomness.Streams.ToArray(),
            restored.Value.Randomness.Streams.ToArray());
    }

    [Fact]
    public void Payload_RejectsADuplicateRandomStream()
    {
        var stream = new RandomStateCapture(
            ContentId.Parse("test.roll"),
            SimulationRandomStream.AlgorithmName,
            SimulationRandomStream.AlgorithmVersion,
            1, 2, 3, 4);
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, [stream, stream])
        };

        var result = SessionCapturePayload.FromJson(
            SessionCapturePayload.ToJson(capture));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture_payload", result.Error?.Code);
    }

    [Fact]
    public async Task WriteAsync_RejectsADuplicateRandomStream()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var stream = new RandomStateCapture(
            ContentId.Parse("test.roll"),
            SimulationRandomStream.AlgorithmName,
            SimulationRandomStream.AlgorithmVersion,
            1, 2, 3, 4);
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, [stream, stream])
        };

        var result = await writer.WriteAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsAnUninitializedRandomStreamList()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, default)
        };

        var result = await writer.WriteAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsANullRandomStreamEntry()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = CaptureWith() with
        {
            Randomness = new RandomnessCapture(42, [null!])
        };

        var result = await writer.WriteAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsANullSystemEntry()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var capture = CaptureWith() with
        {
            Systems = [null!]
        };

        var result = await writer.WriteAsync(capture);

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    [Fact]
    public async Task WriteAsync_RejectsTheSameSystemTwice()
    {
        await using var database = new TestDatabase();
        await using var store = await database.OpenStoreAsync();
        var writer = new SqliteSessionCaptureWriter(store);
        var system = new SystemStateCapture(
            ContentId.Parse("test.counter"), 1, null, null, null);

        var result = await writer.WriteAsync(CaptureWith(system, system));

        Assert.True(result.IsFailure);
        Assert.Equal("composition.invalid_capture", result.Error?.Code);
        Assert.Empty((await store.ListAsync()).Value);
    }

    private static SessionCapture CaptureWith(params SystemStateCapture[] systems)
        => new(SessionId.New(), SnapshotKind.Manual, SessionState.Running,
            new SimulationInstant(2 * TimeSpan.TicksPerSecond), 1,
            new SimulationDuration(TimeSpan.TicksPerSecond), SimulationSpeed.Normal,
            new SimulationDuration(TimeSpan.TicksPerSecond / 2), 0.25m)
        {
            Systems = [.. systems]
        };



    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    /// <summary>Counter whose JSON state must survive a save and a restore.</summary>
    private sealed class CounterSystem : ISimulationSystem, IStatefulSimulationSystem
    {
        public SystemDescriptor Descriptor { get; } = new(
            ContentId.Parse("test.counter"), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.Normal, SimulationDuration.Zero);

        public int Count { get; private set; }

        public ValueTask<Result> InitializeAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public SystemExecutionResult Execute(in SimulationStepContext context)
        {
            Count++;
            return SystemExecutionResult.Completed();
        }

        public ValueTask<Result> StopAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Result.Success());

        public string? CaptureState() => Count == 0 ? null : $"{{\"count\":{Count}}}";

        public Result RestoreState(string? state)
        {
            if (state is null)
            {
                Count = 0;
                return Result.Success();
            }

            try
            {
                Count = System.Text.Json.JsonDocument.Parse(state)
                    .RootElement.GetProperty("count").GetInt32();
                return Result.Success();
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException
                or InvalidOperationException or FormatException)
            {
                return Result.Failure(new Error("test.invalid_state",
                    "The state is not a valid count.", ErrorSeverity.Error));
            }
        }
    }
}
