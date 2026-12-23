using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.Simulation.Time;

namespace Libert.Composition.Tests;

public sealed class PersonalityHistoryRestoreTests
{
    [Fact]
    public async Task Restore_KeepsTheProfileOfTheCharacter()
    {
        await using var database = new TestDatabase();
        SessionCapture capture;
        EntityId characterId;
        var calm = ContentId.Parse("trait.calm");
        var bold = ContentId.Parse("trait.bold");
        var birth = ContentId.Parse("event.birth");
        var wound = ContentId.Parse("event.wound");
        var hair = ContentId.Parse("appearance.hair_color");
        var swim = ContentId.Parse("skill.swim");

        // A character with two traits and two life facts: save and stop.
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

            var bornAt = new SimulationInstant(TimeSpan.TicksPerSecond);
            characterId = CharacterFactory.Create(
                entitySystem.Store, "Ayla", bornAt).Value;
            Assert.True(Personalities.Add(
                entitySystem.Store, characterId, calm).IsSuccess);
            Assert.True(Personalities.Add(
                entitySystem.Store, characterId, bold).IsSuccess);
            Assert.True(History.Add(
                entitySystem.Store, characterId, bornAt, birth).IsSuccess);
            Assert.True(History.Add(
                entitySystem.Store, characterId,
                new SimulationInstant(5 * TimeSpan.TicksPerSecond), wound)
                .IsSuccess);
            Assert.True(Appearances.Set(
                entitySystem.Store, characterId, hair, "black").IsSuccess);
            Assert.True(Skills.Set(
                entitySystem.Store, characterId, swim, 40).IsSuccess);

            var save = await session.SaveAsync();
            Assert.True(save.IsSuccess, $"save failed: {save.Error}");

            var saved = await store.LoadLatestAsync(session.Id);
            Assert.True(saved.IsSuccess, $"load failed: {saved.Error}");
            capture = SqliteSessionCaptureWriter.ReadCapture(saved.Value!).Value;
            Assert.True((await session.StopAsync()).IsSuccess);
        }

        // Restore in a brand-new session: the traits and the facts are there.
        await using var reopened = await database.OpenStoreAsync();
        var loaded = await reopened.LoadLatestAsync(capture.SessionId);
        Assert.True(loaded.IsSuccess, $"reload failed: {loaded.Error}");
        var restoredCapture =
            SqliteSessionCaptureWriter.ReadCapture(loaded.Value!).Value;

        var restoredRandomness = new SimulationRandomness();
        var restoredSystem = NewEntitySystem(restoredRandomness);
        var restoredScheduler = new SimulationScheduler();
        Assert.True(restoredScheduler.Register(restoredSystem).IsSuccess);
        var restored = new SessionCoordinator(restoredCapture.SessionId,
            restoredScheduler,
            timeSource: new FrozenTimeSource(),
            loopOptions: new SimulationLoopOptions(maxTicksPerUpdate: 100),
            saveOptions: new SessionSaveOptions(
                new SqliteSessionCaptureWriter(reopened),
                automaticInterval: null),
            randomness: restoredRandomness);
        var restore = await restored.InitializeRestoredAsync(restoredCapture);
        Assert.True(restore.IsSuccess, $"restore failed: {restore.Error}");

        Assert.Equal(1, restoredSystem.Store.Count);
        Assert.Equal(new[] { calm, bold },
            Personalities.TraitsOf(restoredSystem.Store, characterId)
                .Value.ToArray());
        var feature = Assert.Single(
            Appearances.FeaturesOf(restoredSystem.Store, characterId).Value);
        Assert.Equal(hair, feature.Feature);
        Assert.Equal("black", feature.Value);
        var skill = Assert.Single(
            Skills.LevelsOf(restoredSystem.Store, characterId).Value);
        Assert.Equal(swim, skill.Skill);
        Assert.Equal(40, skill.Level);
        var entries = History.Entries(restoredSystem.Store, characterId).Value;
        Assert.Equal(2, entries.Length);
        Assert.Equal(birth, entries[0].Kind);
        Assert.Equal(TimeSpan.TicksPerSecond, entries[0].When.Ticks);
        Assert.Equal(wound, entries[1].Kind);
        Assert.Equal(5 * TimeSpan.TicksPerSecond, entries[1].When.Ticks);
    }

    /// <summary>Frozen monotonic source: the loop's work budget never defers a tick.</summary>
    private sealed class FrozenTimeSource : IMonotonicTimeSource
    {
        public long GetTimestamp() => 0;

        public TimeSpan GetElapsedTime(long startingTimestamp, long endingTimestamp)
            => TimeSpan.FromTicks(endingTimestamp - startingTimestamp);
    }

    private static EntityStoreSystem NewEntitySystem(
        SimulationRandomness randomness)
    {
        var codecs = new ComponentCodecRegistry();
        Assert.True(codecs.Register(new CharacterIdentityCodec()).IsSuccess);
        Assert.True(codecs.Register(new VitalAttributesCodec()).IsSuccess);
        Assert.True(codecs.Register(new PersonalityCodec()).IsSuccess);
        Assert.True(codecs.Register(new HistoryCodec()).IsSuccess);
        Assert.True(codecs.Register(new AppearanceCodec()).IsSuccess);
        Assert.True(codecs.Register(new SkillsCodec()).IsSuccess);
        return new EntityStoreSystem(
            new EntityStore(randomness.CreateEntityIdFactory()), codecs);
    }
}
