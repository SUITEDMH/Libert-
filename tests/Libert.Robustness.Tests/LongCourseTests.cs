using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Snapshots;
using Libert.Economy;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.World;

namespace Libert.Robustness.Tests;

/// <summary>
/// A long, deterministic run of the living-world systems. The restored world
/// must follow the uninterrupted world exactly, including its random stream.
/// </summary>
public sealed class LongCourseTests
{
    private static readonly EntityId CharacterId =
        new(Guid.Parse("10000000-0000-0000-0000-000000000001"));
    private static readonly EntityId PlainId =
        new(Guid.Parse("10000000-0000-0000-0000-000000000002"));
    private static readonly EntityId ResourceNodeId =
        new(Guid.Parse("10000000-0000-0000-0000-000000000003"));

    [Fact]
    public async Task ThousandTicks_WithRepeatedRestores_MatchContinuousWorld()
    {
        var sessionId = SessionId.New();
        var continuous = new TestWorld(seed: 20261224ul, sessionId: sessionId);
        var restored = new TestWorld(seed: 20261224ul, sessionId: sessionId);
        await continuous.InitializeAsync();
        await restored.InitializeAsync();
        Seed(continuous);
        Seed(restored);

        var continuousPauses = 0;
        var restoredPauses = 0;
        for (var tick = 1; tick <= 1_000; tick++)
        {
            continuousPauses += await AdvanceOneTickAsync(continuous);
            restoredPauses += await AdvanceOneTickAsync(restored);

            AssertSameWorld(continuous, restored, tick);
            AssertInvariants(continuous, tick);
            AssertInvariants(restored, tick);

            if (tick % 250 != 0)
                continue;

            // The capture contains both the entity store and the random
            // streams. Compare it before stopping, then again after a fresh
            // session has restored it: neither path may drift.
            await AssertSameCaptureAsync(continuous, restored, tick);
            Assert.True((await restored.Session.StopAsync()).IsSuccess);
            await restored.RestoreFromLastCaptureAsync();
            Assert.Equal(SessionState.Running, restored.Session.State);
            await AssertSameCaptureAsync(continuous, restored, tick);
            AssertSameWorld(continuous, restored, tick);
        }

        // Needs and health cross zero once; later ticks stay clamped instead
        // of asking for another pause on every resume.
        Assert.Equal(1, continuousPauses);
        Assert.Equal(1, restoredPauses);
        Assert.Equal(new Needs(Needs.MaxValue, 0),
            continuous.Store.Get<Needs>(CharacterId).Value);
        Assert.Equal(0, continuous.Store.Get<VitalAttributes>(CharacterId).Value.Health);
        Assert.Equal(2, continuous.Store.Count);
        Assert.Equal(2, restored.Store.Count);

        Assert.True((await continuous.Session.StopAsync()).IsSuccess);
        Assert.True((await restored.Session.StopAsync()).IsSuccess);
    }

    [Fact]
    public async Task ThousandTicks_Regrowth_RemainsBoundedAcrossRepeatedRestores()
    {
        var sessionId = SessionId.New();
        var continuous = new TestWorld(seed: 20261225ul, sessionId: sessionId,
            includeRegrowth: true);
        var restored = new TestWorld(seed: 20261225ul, sessionId: sessionId,
            includeRegrowth: true);
        await continuous.InitializeAsync();
        await restored.InitializeAsync();
        SeedNode(continuous);
        SeedNode(restored);

        for (var tick = 1; tick <= 1_000; tick++)
        {
            Assert.Equal(0, await AdvanceOneTickAsync(continuous));
            Assert.Equal(0, await AdvanceOneTickAsync(restored));
            AssertNode(continuous, tick);
            AssertNode(restored, tick);
            Assert.Equal(continuous.Store.Get<ResourceNode>(ResourceNodeId).Value,
                restored.Store.Get<ResourceNode>(ResourceNodeId).Value);

            if (tick % 250 != 0)
                continue;

            await AssertSameCaptureAsync(continuous, restored, tick);
            Assert.True((await restored.Session.StopAsync()).IsSuccess);
            await restored.RestoreFromLastCaptureAsync();
            Assert.Equal(SessionState.Running, restored.Session.State);
            await AssertSameCaptureAsync(continuous, restored, tick);
            AssertNode(restored, tick);
        }

        Assert.Equal(3,
            continuous.Store.Get<ResourceNode>(ResourceNodeId).Value.Quantity);
        Assert.Equal(3,
            restored.Store.Get<ResourceNode>(ResourceNodeId).Value.Quantity);
        Assert.Equal(1, continuous.Store.Count);
        Assert.Equal(1, restored.Store.Count);

        Assert.True((await continuous.Session.StopAsync()).IsSuccess);
        Assert.True((await restored.Session.StopAsync()).IsSuccess);
    }

    private static void SeedNode(TestWorld world)
    {
        Assert.True(world.Store.AddEntity(ResourceNodeId).IsSuccess);
        Assert.True(world.Store.Add(ResourceNodeId, new ResourceNode(
            ContentId.Parse("prehistoire.item.fruit"), 1, 3)).IsSuccess);
    }

    private static void AssertNode(TestWorld world, int tick)
    {
        var node = world.Store.Get<ResourceNode>(ResourceNodeId);
        Assert.True(node.IsSuccess, node.Error?.Message);
        Assert.InRange(node.Value.Quantity, 1, 3);
        Assert.Equal(3, node.Value.Capacity);
        Assert.True(world.Session.LastCompletedTickIndex >= tick - 1,
            $"tick {tick} : horloge incohérente");
    }

    private static void Seed(TestWorld world)
    {
        Assert.True(world.Store.AddEntity(CharacterId).IsSuccess);
        Assert.True(world.Store.Add(CharacterId,
            new CharacterIdentity("Ayla", new SimulationInstant(0))).IsSuccess);
        Assert.True(world.Store.Add(CharacterId,
            new VitalAttributes(VitalAttributes.MaxHealth)).IsSuccess);
        Assert.True(world.Store.Add(CharacterId, Needs.Fresh).IsSuccess);
        Assert.True(world.Store.Add(CharacterId,
            new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.True(world.Store.Add(CharacterId,
            new Walker(new WorldPosition(10, 0), SpeedPerSecond: 3,
                CarryUnitTicks: 0)).IsSuccess);

        Assert.True(world.Store.AddEntity(PlainId).IsSuccess);
        Assert.True(world.Store.Add(PlainId,
            new Zone("plaine", new ZoneBounds(-20, -20, 20, 20), null)).IsSuccess);
    }

    private static async Task<int> AdvanceOneTickAsync(TestWorld world)
    {
        var update = world.Session.Update(TimeSpan.FromSeconds(1));
        Assert.True(update.IsSuccess, update.Error?.Message);
        Assert.Equal(1, update.Value.TicksExecuted);

        var pauses = 0;
        if (world.Session.State == SessionState.Paused)
        {
            pauses = 1;
            Assert.True((await world.Session.ResumeAsync()).IsSuccess);
        }

        Assert.Equal(SessionState.Running, world.Session.State);
        return pauses;
    }

    private static void AssertInvariants(TestWorld world, int tick)
    {
        Assert.Equal(2, world.Store.Count);
        Assert.Equal(2, world.Store.All().Distinct().Count());
        var needs = world.Store.Get<Needs>(CharacterId).Value;
        Assert.InRange(needs.Hunger, 0, Needs.MaxValue);
        Assert.InRange(needs.Energy, 0, Needs.MaxValue);
        var health = world.Store.Get<VitalAttributes>(CharacterId).Value.Health;
        Assert.InRange(health, 0, VitalAttributes.MaxHealth);
        var position = world.Store.Get<Location>(CharacterId).Value.Position;
        Assert.InRange(position.X, -20L, 20L);
        Assert.InRange(position.Y, -20L, 20L);
        Assert.True(world.Session.LastCompletedTickIndex >= tick - 1,
            $"tick {tick} : horloge incohérente");
    }

    private static void AssertSameWorld(
        TestWorld continuous, TestWorld restored, int tick)
    {
        Assert.Equal(continuous.Store.Count, restored.Store.Count);
        Assert.Equal(continuous.Store.Get<Needs>(CharacterId).Value,
            restored.Store.Get<Needs>(CharacterId).Value);
        Assert.Equal(continuous.Store.Get<VitalAttributes>(CharacterId).Value,
            restored.Store.Get<VitalAttributes>(CharacterId).Value);
        Assert.Equal(continuous.Store.Get<Location>(CharacterId).Value,
            restored.Store.Get<Location>(CharacterId).Value);
        Assert.Equal(continuous.Store.Get<Walker>(CharacterId).Value,
            restored.Store.Get<Walker>(CharacterId).Value);
        Assert.Equal(continuous.Store.Get<Zone>(PlainId).Value,
            restored.Store.Get<Zone>(PlainId).Value);
        Assert.True(continuous.Session.LastCompletedTickIndex
            == restored.Session.LastCompletedTickIndex,
            $"tick {tick} : les deux sessions ne sont pas au même tick");
    }

    private static async Task AssertSameCaptureAsync(
        TestWorld continuous, TestWorld restored, int tick)
    {
        Assert.True((await continuous.Session.SaveAsync()).IsSuccess);
        Assert.True((await restored.Session.SaveAsync()).IsSuccess);
        Assert.NotNull(continuous.Writer.Last);
        Assert.NotNull(restored.Writer.Last);
        Assert.Equal(
            SessionCapturePayload.ToJson(continuous.Writer.Last!),
            SessionCapturePayload.ToJson(restored.Writer.Last!));
        Assert.Equal(tick - 1, continuous.Session.LastCompletedTickIndex);
        Assert.Equal(tick - 1, restored.Session.LastCompletedTickIndex);
    }
}
