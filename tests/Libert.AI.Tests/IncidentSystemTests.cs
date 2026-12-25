using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI.Tests;

/// <summary>
/// Weather incidents: a storm may strike the living once a day, at the
/// era's chance, costing a fixed amount of health, publishing the fact
/// and asking for the pause on the first crossing to zero.
/// </summary>
public sealed class IncidentSystemTests
{
    [Fact]
    public void Execute_WithoutAStorm_NeverStrikes()
    {
        var store = new EntityStore();
        var target = store.Create().Value;
        Assert.True(store.Set(target, new VitalAttributes(80)).IsSuccess);
        var climate = store.Create().Value;
        Assert.True(store.Set(climate,
            new Climate(Season.Winter, WeatherKind.Rain)).IsSuccess);
        var system = new IncidentSystem(store, StartedRandomness(3),
            stormChance: 1);

        var result = system.Execute(Step(0));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(80, store.Get<VitalAttributes>(target).Value.Health);
    }

    [Fact]
    public void Execute_AStormAtFullChance_StrikesAndPublishesTheFact()
    {
        var store = new EntityStore();
        var target = store.Create().Value;
        Assert.True(store.Set(target, new VitalAttributes(80)).IsSuccess);
        var climate = store.Create().Value;
        Assert.True(store.Set(climate,
            new Climate(Season.Summer, WeatherKind.Storm)).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        IncidentOccurred? heard = null;
        using var subscription = dispatcher.Subscribe<IncidentOccurred>(
            "test", 0, struck => heard = struck);
        var system = new IncidentSystem(store, StartedRandomness(3),
            dispatcher, stormChance: 1);

        var result = system.Execute(Step(0));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(80 - IncidentSystem.DamagePerStrike,
            store.Get<VitalAttributes>(target).Value.Health);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal(IncidentEvents.StormDamage, heard!.Kind);
        Assert.Equal(IncidentSystem.DamagePerStrike, heard.Magnitude);
        Assert.Equal(target, heard.Target);
    }

    [Fact]
    public void Execute_AStormAtZeroChance_NeverStrikes()
    {
        var store = new EntityStore();
        var target = store.Create().Value;
        Assert.True(store.Set(target, new VitalAttributes(80)).IsSuccess);
        var climate = store.Create().Value;
        Assert.True(store.Set(climate,
            new Climate(Season.Summer, WeatherKind.Storm)).IsSuccess);
        var system = new IncidentSystem(store, StartedRandomness(3),
            stormChance: 0);

        var result = system.Execute(Step(0));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(80, store.Get<VitalAttributes>(target).Value.Health);
    }

    [Fact]
    public void Execute_TheStrikeCrossingZero_AsksForThePauseOnce()
    {
        var store = new EntityStore();
        var target = store.Create().Value;
        Assert.True(store.Set(target,
            new VitalAttributes(IncidentSystem.DamagePerStrike - 1))
            .IsSuccess);
        var climate = store.Create().Value;
        Assert.True(store.Set(climate,
            new Climate(Season.Summer, WeatherKind.Storm)).IsSuccess);
        var system = new IncidentSystem(store, StartedRandomness(3),
            stormChance: 1);

        var first = system.Execute(Step(0));
        Assert.Equal(SystemExecutionStatus.Completed, first.Status);
        Assert.True(first.PauseRequested);
        Assert.Equal(0, store.Get<VitalAttributes>(target).Value.Health);

        // A corpse is left alone: no second strike, no second pause.
        var second = system.Execute(Step(0));
        Assert.Equal(SystemExecutionStatus.Completed, second.Status);
        Assert.False(second.PauseRequested);
    }

    [Fact]
    public void Execute_NoLivingTarget_SucceedsSilently()
    {
        var store = new EntityStore();
        var climate = store.Create().Value;
        Assert.True(store.Set(climate,
            new Climate(Season.Summer, WeatherKind.Storm)).IsSuccess);
        var system = new IncidentSystem(store, StartedRandomness(3),
            stormChance: 1);

        var result = system.Execute(Step(0));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
    }

    [Fact]
    public void Constructor_AChanceOutsideTheRange_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new IncidentSystem(new EntityStore(),
                StartedRandomness(1), null, stormChance: 1.5));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new IncidentSystem(new EntityStore(),
                StartedRandomness(1), null, stormChance: -0.1));
    }

    private static SimulationStepContext Step(long instantTicks)
        => new(SessionId.New(), 0, new SimulationInstant(instantTicks),
            new SimulationDuration(TimeSpan.TicksPerDay));

    private static SimulationRandomness StartedRandomness(ulong seed)
    {
        var randomness = new SimulationRandomness(seed);
        randomness.StartSession();
        return randomness;
    }
}
