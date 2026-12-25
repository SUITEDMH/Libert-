using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI.Tests;

/// <summary>
/// Season and weather: the season turns with the clock on the era's
/// days-per-season rule, the weather comes from the session's own
/// stream, and both turns are published as domain events.
/// </summary>
public sealed class WeatherSystemTests
{
    [Fact]
    public void Execute_WithTheClockAtZero_StaysInSpringAndClear()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Climate(Season.Spring, WeatherKind.Clear))
            .IsSuccess);
        var system = new WeatherSystem(store, StartedRandomness(11));

        var result = system.Execute(Step(0));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        var climate = store.Get<Climate>(id).Value;
        Assert.Equal(Season.Spring, climate.Season);
        Assert.Equal(WeatherKind.Clear, climate.Weather);
    }

    [Fact]
    public void Execute_PastTheSeasonLength_TurnsTheSeasonAndPublishesIt()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Climate(Season.Spring, WeatherKind.Clear))
            .IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        SeasonChanged? heard = null;
        using var subscription = dispatcher.Subscribe<SeasonChanged>(
            "test", 0, turned => heard = turned);
        var system = new WeatherSystem(store, StartedRandomness(11),
            dispatcher, daysPerSeason: 3);

        // Day3 with three-day seasons: spring becomes summer.
        var result = system.Execute(Step(3L * TimeSpan.TicksPerDay));

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(Season.Summer, store.Get<Climate>(id).Value.Season);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal(Season.Spring, heard!.Previous);
        Assert.Equal(Season.Summer, heard.Current);
    }

    [Fact]
    public void Execute_WithAnUnchangedClimate_PublishesNothing()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        // Whatever the stream draws, the second run over the same day
        // finds the climate already updated and stays silent.
        var system = new WeatherSystem(store, StartedRandomness(11));
        var at = Step(0);
        system.Execute(at);
        var dispatcher = new DomainEventDispatcher();

        var second = new WeatherSystem(store, StartedRandomness(11), dispatcher);
        var result = second.Execute(at);

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Empty(dispatcher.DispatchPending());
    }

    [Fact]
    public void Execute_ANonPositiveDaysPerSeason_IsRefusedAtConstruction()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WeatherSystem(new EntityStore(), StartedRandomness(1), null, 0));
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
