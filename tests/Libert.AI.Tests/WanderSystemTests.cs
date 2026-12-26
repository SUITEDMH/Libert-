using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Randomness;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.AI.Tests;

public sealed class WanderSystemTests
{
    [Fact]
    public void Execute_WalksStraightToTheTargetByTheStep()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0)))
            .IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(100, 0), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(42));

        var result = system.Execute(Step());

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(new WorldPosition(10, 0),
            store.Get<Location>(id).Value.Position);
        var walker = store.Get<Walker>(id).Value;
        Assert.Equal(new WorldPosition(100, 0), walker.Target);
        Assert.Equal(0, walker.CarryUnitTicks);
    }

    [Fact]
    public void Execute_CarriesTheFractionOfSubSecondSteps()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0)))
            .IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(100, 0), SpeedPerSecond: 5,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(42));
        var tenth = Step(TimeSpan.TicksPerSecond / 10);

        // 0.1 s at 5 units per second earns half a unit: nothing moves yet.
        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(tenth).Status);
        Assert.Equal(new WorldPosition(0, 0),
            store.Get<Location>(id).Value.Position);
        Assert.Equal(5_000_000, store.Get<Walker>(id).Value.CarryUnitTicks);

        // The second tenth completes the unit and the walker takes it.
        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(tenth).Status);
        Assert.Equal(new WorldPosition(1, 0),
            store.Get<Location>(id).Value.Position);
        Assert.Equal(0, store.Get<Walker>(id).Value.CarryUnitTicks);

        // The third tenth earns another half unit and waits.
        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(tenth).Status);
        Assert.Equal(new WorldPosition(1, 0),
            store.Get<Location>(id).Value.Position);
        Assert.Equal(5_000_000, store.Get<Walker>(id).Value.CarryUnitTicks);
    }

    [Fact]
    public void Execute_OnArrival_RedrawsTheNextTargetInsideTheZone()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "plain",
            new ZoneBounds(0, 0, 100, 100)).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(5, 5)))
            .IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(5, 5), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(42));

        var result = system.Execute(Step());

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        var walker = store.Get<Walker>(id).Value;
        Assert.InRange(walker.Target.X, 0, 100);
        Assert.InRange(walker.Target.Y, 0, 100);
        Assert.Equal(0, walker.CarryUnitTicks);
    }

    [Fact]
    public void Execute_WithoutALocation_FailsLoudly()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(1, 1), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(42));

        var result = system.Execute(Step());

        Assert.Equal(SystemExecutionStatus.Failed, result.Status);
        Assert.Equal("ai.walker_without_location", result.Error?.Code);
    }

    [Fact]
    public void Execute_WithoutAWalker_LeavesTheEntityAlone()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(7, 7)))
            .IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(42));

        var result = system.Execute(Step());

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(new WorldPosition(7, 7),
            store.Get<Location>(id).Value.Position);
    }

    [Fact]
    public void Execute_OutsideEveryZone_KeepsStandingOnTheGoal()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(3, 3)))
            .IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(3, 3), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(42));

        var result = system.Execute(Step());

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(new WorldPosition(3, 3),
            store.Get<Location>(id).Value.Position);
        Assert.Equal(new WorldPosition(3, 3),
            store.Get<Walker>(id).Value.Target);
    }

    [Fact]
    public void Execute_WithTheSameSeed_WalksTheSamePath()
    {
        var first = WalkAPath(seed: 42);
        var second = WalkAPath(seed: 42);

        Assert.Equal(first.Locations, second.Locations);
        Assert.Equal(first.Targets, second.Targets);

        // Another seed takes another path: the behaviour really is drawn
        // from the session stream and not from anything global.
        var other = WalkAPath(seed: 43);
        Assert.NotEqual(first.Targets, other.Targets);
    }

    /// <summary>Eight ticks of one walker over a zone, path recorded.</summary>
    private static (List<WorldPosition> Locations, List<WorldPosition> Targets)
        WalkAPath(ulong seed)
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "plain",
            new ZoneBounds(0, 0, 100, 100)).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0)))
            .IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(60, 40), SpeedPerSecond: 13,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(seed));

        var locations = new List<WorldPosition>();
        var targets = new List<WorldPosition>();
        for (var tick = 0; tick < 8; tick++)
        {
            Assert.Equal(SystemExecutionStatus.Completed,
                system.Execute(Step(tick: tick)).Status);
            locations.Add(store.Get<Location>(id).Value.Position);
            targets.Add(store.Get<Walker>(id).Value.Target);
        }

        return (locations, targets);
    }

    [Fact]
    public void Execute_NeverStepsIntoACollisionZone()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var waterBounds = new ZoneBounds(10, 0, 12, 10);
        Assert.True(Zones.Create(store, "eau", waterBounds, plain,
            blocksMovement: true).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0)))
            .IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(100, 0), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(42));

        // The straight path to (100, 0) crosses the water: every run must
        // leave the walker on the near bank, never inside the band.
        for (var tick = 0; tick < 8; tick++)
        {
            Assert.Equal(SystemExecutionStatus.Completed,
                system.Execute(Step(tick: tick)).Status);
            var position = store.Get<Location>(id).Value.Position;
            Assert.False(waterBounds.Contains(position),
                $"walker entered the water at ({position.X}, {position.Y})");
        }
    }

    [Fact]
    public void Execute_ATargetInsideTheWater_IsNeverEntered()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 100, 100)).Value;
        var waterBounds = new ZoneBounds(10, 0, 12, 10);
        Assert.True(Zones.Create(store, "eau", waterBounds, plain,
            blocksMovement: true).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(new WorldPosition(0, 0)))
            .IsSuccess);
        // The goal itself sits in the water: the walker must bounce at the
        // bank and re-target instead of drowning on the way there.
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(11, 5), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(7));

        for (var tick = 0; tick < 16; tick++)
        {
            Assert.Equal(SystemExecutionStatus.Completed,
                system.Execute(Step(tick: tick)).Status);
            var position = store.Get<Location>(id).Value.Position;
            Assert.False(waterBounds.Contains(position),
                $"walker entered the water at ({position.X}, {position.Y})");
        }
    }

    private static SimulationRandomness StartedRandomness(ulong seed)
    {
        var randomness = new SimulationRandomness(seed);
        randomness.StartSession();
        return randomness;
    }

    private static SimulationStepContext Step(
        long deltaTicks = TimeSpan.TicksPerSecond, long tick = 0)
        => new(SessionId.New(), tick, new SimulationInstant(tick * deltaTicks),
            new SimulationDuration(deltaTicks));
}

/// <summary>
/// On-demand simulation (ARCH-007 §3.3): a walker outside the focus
/// area freezes, one on the border still walks.
/// </summary>
public sealed class WanderFocusTests
{
    [Fact]
    public void Execute_AWalkerOutsideTheFocusArea_IsFrozen()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 100, 100)).IsSuccess);
        var focus = store.Create().Value;
        Assert.True(store.Set(focus,
            new Location(new WorldPosition(0, 0))).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(
            new WorldPosition(50, 50))).IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(60, 60), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(5),
            focus, radiusCells: 10);

        for (var tick = 0; tick < 4; tick++)
        {
            Assert.Equal(SystemExecutionStatus.Completed,
                system.Execute(Step(tick: tick)).Status);
            var position = store.Get<Location>(id).Value.Position;
            Assert.Equal(new WorldPosition(50, 50), position);
        }
    }

    [Fact]
    public void Execute_AWalkerOnTheFocusBorder_StillWalks()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 100, 100)).IsSuccess);
        var focus = store.Create().Value;
        Assert.True(store.Set(focus,
            new Location(new WorldPosition(0, 0))).IsSuccess);
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(
            new WorldPosition(10, 0))).IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(30, 0), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(5),
            focus, radiusCells: 10);

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(Step(tick: 0)).Status);
        var position = store.Get<Location>(id).Value.Position;
        Assert.NotEqual(new WorldPosition(10, 0), position);
    }

    [Fact]
    public void Execute_FocusProvider_UsesTheFocusWhenItBecomesReadable()
    {
        var store = new EntityStore();
        Assert.True(Zones.Create(store, "plaine",
            new ZoneBounds(0, 0, 100, 100)).IsSuccess);
        var focus = store.Create().Value;
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(
            new WorldPosition(50, 50))).IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(60, 60), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        var system = new WanderSystem(store, StartedRandomness(5),
            radiusCells: 10, focusProvider: () => focus);

        // No readable location yet: the generic Interest contract fails open.
        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(Step(tick: 0)).Status);
        Assert.NotEqual(new WorldPosition(50, 50),
            store.Get<Location>(id).Value.Position);

        // Once the host has a player location, the same system must filter.
        Assert.True(store.Set(focus,
            new Location(new WorldPosition(0, 0))).IsSuccess);
        Assert.True(store.Set(id, new Location(
            new WorldPosition(50, 50))).IsSuccess);
        Assert.True(store.Set(id, new Walker(
                new WorldPosition(60, 60), SpeedPerSecond: 10,
                CarryUnitTicks: 0)).IsSuccess);
        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(Step(tick: 1)).Status);
        Assert.Equal(new WorldPosition(50, 50),
            store.Get<Location>(id).Value.Position);
    }

    private static SimulationStepContext Step(int tick)
        => new(Libert.Core.Identity.SessionId.New(), tick,
            new Libert.Core.Time.SimulationInstant(
                (long)tick * TimeSpan.TicksPerSecond),
            new Libert.Core.Time.SimulationDuration(
                TimeSpan.TicksPerSecond));

    private static SimulationRandomness StartedRandomness(ulong seed)
    {
        var randomness = new SimulationRandomness(seed);
        randomness.StartSession();
        return randomness;
    }
}
