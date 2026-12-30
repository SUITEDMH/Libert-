using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Composition.Tests;

/// <summary>
/// Proves that the active region projection, rather than a second spatial rule
/// in each system, is the entity selection contract used by scheduled systems.
/// </summary>
public sealed class DynamicRegionSystemFilteringTests
{
    [Fact]
    public async Task Scheduler_FiltersNeedsAndHealthWithTheirSecondaryReads()
    {
        var world = new WorldFixture();
        world.AddNeedsAndVitals(world.Near, new Needs(10, 80), health: 50);
        world.AddNeedsAndVitals(world.Far, new Needs(10, 80), health: 50);
        var streamer = world.Streamer();
        var scheduler = await StartedScheduler(
            streamer,
            new NeedsSystem(world.Store),
            new HealthSystem(world.Store));

        var records = scheduler.Execute(Step(TimeSpan.TicksPerSecond));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.Equal(new Needs(11, 79), world.Store.Get<Needs>(world.Near).Value);
        Assert.Equal(51, world.Store.Get<VitalAttributes>(world.Near).Value.Health);
        Assert.False(world.Store.Contains(world.Far));
        Assert.NotNull(streamer.CaptureState());
        Assert.Equal(new Needs(10, 80),
            streamer.ArchiveStore.Get<Needs>(world.Far).Value);
        Assert.Equal(50,
            streamer.ArchiveStore.Get<VitalAttributes>(world.Far).Value.Health);
    }

    [Fact]
    public async Task Scheduler_FiltersAgingWithoutAdvancingArchivedCharacters()
    {
        var world = new WorldFixture();
        world.AddCharacter(world.Near, "Near", bornAt: new SimulationInstant(0));
        world.AddCharacter(world.Far, "Far", bornAt: new SimulationInstant(0));
        var streamer = world.Streamer();
        var scheduler = await StartedScheduler(
            streamer, new AgingSystem(world.Store, lifespanYears: 40));
        var oldAge = 41L * Ages.TicksPerYear;

        var records = scheduler.Execute(Step(oldAge));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.Equal(0, world.Store.Get<VitalAttributes>(world.Near).Value.Health);
        Assert.False(world.Store.Contains(world.Far));
        Assert.NotNull(streamer.CaptureState());
        Assert.Equal(VitalAttributes.MaxHealth,
            streamer.ArchiveStore.Get<VitalAttributes>(world.Far).Value.Health);
        Assert.Empty(History.Entries(streamer.ArchiveStore, world.Far).Value);
    }

    [Fact]
    public async Task Scheduler_KeepsGlobalClimateButFiltersIncidentTargets()
    {
        var world = new WorldFixture();
        Assert.True(world.Store.Set(world.Near, new VitalAttributes(80)).IsSuccess);
        Assert.True(world.Store.Set(world.Far, new VitalAttributes(80)).IsSuccess);
        Assert.True(world.Store.Set(world.Climate,
            new Climate(Season.Summer, WeatherKind.Storm)).IsSuccess);
        var streamer = world.Streamer();
        var scheduler = await StartedScheduler(streamer,
            new IncidentSystem(world.Store, StartedRandomness(3), stormChance: 1));

        var records = scheduler.Execute(Step(0, delta: TimeSpan.FromTicks(TimeSpan.TicksPerDay)));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.Equal(80 - IncidentSystem.DamagePerStrike,
            world.Store.Get<VitalAttributes>(world.Near).Value.Health);
        Assert.False(world.Store.Contains(world.Far));
        Assert.NotNull(streamer.CaptureState());
        Assert.Equal(80,
            streamer.ArchiveStore.Get<VitalAttributes>(world.Far).Value.Health);
    }

    [Fact]
    public async Task Scheduler_WeatherRemainsGlobalWhileDistantRegionsAreUnloaded()
    {
        var world = new WorldFixture();
        var streamer = world.Streamer();
        var scheduler = await StartedScheduler(streamer,
            new WeatherSystem(world.Store, StartedRandomness(11), daysPerSeason: 3));

        var records = scheduler.Execute(Step(
            3L * TimeSpan.TicksPerDay,
            delta: TimeSpan.FromTicks(TimeSpan.TicksPerDay)));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.False(world.Store.Contains(world.FarRegion));
        Assert.Equal(Season.Summer,
            world.Store.Get<Climate>(world.Climate).Value.Season);
    }

    [Fact]
    public async Task Scheduler_FiltersWanderWithoutAdvancingArchivedWalkers()
    {
        var world = new WorldFixture();
        Assert.True(world.Store.Add(world.Near,
            new Walker(new WorldPosition(8, 6), SpeedPerSecond: 10, CarryUnitTicks: 0)).IsSuccess);
        Assert.True(world.Store.Add(world.Far,
            new Walker(new WorldPosition(107, 105), SpeedPerSecond: 10, CarryUnitTicks: 0)).IsSuccess);
        var streamer = world.Streamer();
        var scheduler = await StartedScheduler(streamer,
            new WanderSystem(world.Store, StartedRandomness(19),
                focusProvider: () => world.Player, radiusCells: 12));

        var records = scheduler.Execute(Step(TimeSpan.TicksPerSecond));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.Equal(new WorldPosition(8, 6),
            world.Store.Get<Location>(world.Near).Value.Position);
        Assert.False(world.Store.Contains(world.Far));
        Assert.NotNull(streamer.CaptureState());
        Assert.Equal(new WorldPosition(105, 105),
            streamer.ArchiveStore.Get<Location>(world.Far).Value.Position);
        Assert.Equal(new WorldPosition(107, 105),
            streamer.ArchiveStore.Get<Walker>(world.Far).Value.Target);
    }

    [Fact]
    public async Task Scheduler_FiltersRegrowthWithoutAddingAnEconomyWorldDependency()
    {
        var world = new WorldFixture();
        var fruit = ContentId.Parse("prehistoire.item.fruit");
        Assert.True(world.Store.Set(world.Near,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        Assert.True(world.Store.Set(world.Far,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        var streamer = world.Streamer();
        var scheduler = await StartedScheduler(
            streamer, new RegrowthSystem(world.Store));

        var records = scheduler.Execute(Step(RegrowthSystem.DefaultInterval.Ticks));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.Equal(2, world.Store.Get<ResourceNode>(world.Near).Value.Quantity);
        Assert.False(world.Store.Contains(world.Far));
        Assert.NotNull(streamer.CaptureState());
        Assert.Equal(1,
            streamer.ArchiveStore.Get<ResourceNode>(world.Far).Value.Quantity);
    }

    [Fact]
    public void Projection_ResourceStatesKeepHarvestRegrowthAndArchiveConsistent()
    {
        var world = new WorldFixture();
        var fruit = ContentId.Parse("prehistoire.item.fruit");
        Assert.True(world.Store.Set(world.Near,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        Assert.True(world.Store.Set(world.Far,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        var streamer = world.Streamer();
        Assert.True(streamer.Update().IsSuccess);
        var regrowth = new RegrowthSystem(world.Store);

        Assert.Equal(SystemExecutionStatus.Completed,
            regrowth.Execute(new SimulationStepContext()).Status);
        Assert.Equal(2, world.Store.Get<ResourceNode>(world.Near).Value.Quantity);
        Assert.False(world.Store.Contains(world.Far));
        Assert.Equal(ResourceNodeProjectionState.Active,
            ResourceState(streamer, world.Near));
        Assert.Equal(ResourceNodeProjectionState.Archived,
            ResourceState(streamer, world.Far));
        Assert.Equal(2, streamer.ArchiveStore.Get<ResourceNode>(
            world.Near).Value.Quantity);
        Assert.Equal(1, streamer.ArchiveStore.Get<ResourceNode>(
            world.Far).Value.Quantity);

        // Taking the last two units removes the entity, not only its component.
        // The next archive synchronization must not resurrect that node.
        Assert.True(Harvesting.Take(world.Store, world.Player, world.Near, 2).IsSuccess);
        Assert.False(world.Store.Contains(world.Near));
        Assert.Equal(ResourceNodeProjectionState.Missing,
            ResourceState(streamer, world.Near));
        Assert.False(streamer.ArchiveStore.Contains(world.Near));
        Assert.Equal(2, Stocks.Quantity(world.Store, world.Player, fruit).Value);

        Assert.Equal(SystemExecutionStatus.Completed,
            regrowth.Execute(new SimulationStepContext()).Status);
        Assert.False(world.Store.Contains(world.Near));
        Assert.Equal(1, streamer.ArchiveStore.Get<ResourceNode>(
            world.Far).Value.Quantity);

        // Reload the distant region: its frozen quantity is restored, while the
        // depleted node stays absent from both stores and from later plans.
        Assert.True(world.Store.Set(world.Player,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        Assert.True(streamer.Update().IsSuccess);
        Assert.True(world.Store.Contains(world.Far));
        Assert.False(world.Store.Contains(world.Near));
        Assert.False(streamer.ArchiveStore.Contains(world.Near));
        Assert.Equal(ResourceNodeProjectionState.Missing,
            ResourceState(streamer, world.Near));
        Assert.Equal(ResourceNodeProjectionState.Active,
            ResourceState(streamer, world.Far));
        Assert.Equal(1, world.Store.Get<ResourceNode>(world.Far).Value.Quantity);

        Assert.Equal(SystemExecutionStatus.Completed,
            regrowth.Execute(new SimulationStepContext()).Status);
        _ = streamer.CaptureState();
        Assert.Equal(2, streamer.ArchiveStore.Get<ResourceNode>(
            world.Far).Value.Quantity);
        Assert.False(streamer.ArchiveStore.Contains(world.Near));
    }

    [Fact]
    public void Projection_PendingStatesFollowAnExplicitDeferredFocus()
    {
        var world = new WorldFixture();
        var fruit = ContentId.Parse("prehistoire.item.fruit");
        Assert.True(world.Store.Set(world.Near,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        Assert.True(world.Store.Set(world.Far,
            new ResourceNode(fruit, Quantity: 1, Capacity: 3)).IsSuccess);
        var estimate = TimeSpan.Zero;
        var streamer = new DynamicRegionStreamer(
            world.Store, SessionCodecs.Build(), focusProvider: () => world.Player,
            radiusCells: 12,
            transitionOptions: new DynamicRegionTransitionOptions(
                maxDuration: TimeSpan.FromMilliseconds(1),
                estimateDuration: _ => estimate));
        Assert.True(streamer.Update().IsSuccess);
        estimate = TimeSpan.FromMilliseconds(10);

        var deferred = streamer.Update(new WorldPosition(105, 105));

        Assert.True(deferred.IsSuccess, deferred.Error?.Message);
        Assert.True(deferred.Value.Deferred);
        Assert.Equal(ResourceNodeProjectionState.PendingUnload,
            ResourceState(streamer, world.Near));
        Assert.Equal(ResourceNodeProjectionState.PendingLoad,
            ResourceState(streamer, world.Far));
    }

    private static ResourceNodeProjectionState ResourceState(
        DynamicRegionStreamer streamer, EntityId id)
    {
        var state = streamer.GetResourceNodeProjectionState(id);
        Assert.True(state.IsSuccess, state.Error?.Message);
        return state.Value;
    }

    [Fact]
    public async Task Scheduler_FailsOpenForEverySystemWhenFocusBecomesUnreadable()
    {
        var world = new WorldFixture();
        world.AddNeedsAndVitals(world.Near, new Needs(10, 80), health: 50);
        world.AddNeedsAndVitals(world.Far, new Needs(10, 80), health: 50);
        EntityId? focus = world.Player;
        var streamer = world.Streamer(() => focus);
        var scheduler = await StartedScheduler(
            streamer, new NeedsSystem(world.Store));
        Assert.True(scheduler.Execute(Step(TimeSpan.TicksPerSecond)).Count > 0);
        Assert.False(world.Store.Contains(world.Far));

        focus = null;
        var records = scheduler.Execute(Step(2 * TimeSpan.TicksPerSecond, tickIndex: 2));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.True(world.Store.Contains(world.Far));
        Assert.Equal(new Needs(11, 79), world.Store.Get<Needs>(world.Far).Value);
    }

    [Fact]
    public async Task Scheduler_KeepsTheDesignatedHeirAsASuccessionDependency()
    {
        var world = new WorldFixture();
        var family = Families.Create(world.Store, "Dawn").Value;
        world.AddCharacter(world.Near, "Head", bornAt: new SimulationInstant(0));
        world.AddCharacter(world.Far, "Heir",
            bornAt: new SimulationInstant(40L * Ages.TicksPerYear));
        Assert.True(world.Store.Add(world.Near,
            new FamilyMembership(family, FamilyRole.Head)).IsSuccess);
        Assert.True(world.Store.Add(world.Far,
            new FamilyMembership(family, FamilyRole.Member)).IsSuccess);
        Assert.True(Succession.Designate(world.Store, family, world.Far,
            new SimulationInstant(40L * Ages.TicksPerYear)).IsSuccess);
        var streamer = world.Streamer();
        var scheduler = await StartedScheduler(
            streamer, new AgingSystem(world.Store, lifespanYears: 40));

        var records = scheduler.Execute(Step(41L * Ages.TicksPerYear));

        Assert.DoesNotContain(records,
            record => record.Result.Status == SystemExecutionStatus.Failed);
        Assert.True(world.Store.Contains(world.Far),
            "The designated heir must remain loaded while the active head needs succession.");
        Assert.Equal(FamilyRole.Member,
            world.Store.Get<FamilyMembership>(world.Near).Value.Role);
        Assert.Equal(FamilyRole.Head,
            world.Store.Get<FamilyMembership>(world.Far).Value.Role);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Update_ClosesIncomingSymmetricFamilyLinks(bool alliance)
    {
        var world = new WorldFixture();
        var family = Families.Create(world.Store, "Dawn").Value;
        var other = Families.Create(world.Store, "Dusk").Value;
        Assert.True(world.Store.Add(other,
            new Location(new WorldPosition(105, 105))).IsSuccess);
        if (alliance)
            Assert.True(Alliances.Form(world.Store, other, family,
                SimulationInstant.Zero).IsSuccess);
        else
            Assert.True(Conflicts.Declare(world.Store, other, family,
                SimulationInstant.Zero).IsSuccess);
        var streamer = world.Streamer();

        var updated = streamer.Update();

        Assert.True(updated.IsSuccess, updated.Error?.Message);
        Assert.True(world.Store.Contains(other),
            "The active family must retain the family carrying its incoming link.");
        if (alliance)
            Assert.True(Alliances.AreAllied(world.Store, family, other).Value);
        else
            Assert.True(Conflicts.AreInConflict(world.Store, family, other).Value);
    }

    private static async Task<SimulationScheduler> StartedScheduler(
        DynamicRegionStreamer streamer,
        params ISimulationSystem[] systems)
    {
        var scheduler = new SimulationScheduler();
        Assert.True(scheduler.Register(streamer).IsSuccess);
        foreach (var system in systems)
            Assert.True(scheduler.Register(system).IsSuccess);
        Assert.True((await scheduler.InitializeAsync()).IsSuccess);
        return scheduler;
    }

    private static SimulationStepContext Step(
        long instantTicks,
        long tickIndex = 1,
        TimeSpan? delta = null)
        => new(
            SessionId.New(),
            tickIndex,
            new SimulationInstant(instantTicks),
            new SimulationDuration((delta ?? TimeSpan.FromTicks(TimeSpan.TicksPerSecond)).Ticks));

    private static SimulationRandomness StartedRandomness(ulong seed)
    {
        var randomness = new SimulationRandomness(seed);
        randomness.StartSession();
        return randomness;
    }

    private sealed class WorldFixture
    {
        public WorldFixture()
        {
            NearZone = Entity(Store, Guid.NewGuid(),
                new Zone("near", new ZoneBounds(0, 0, 10, 10), null));
            FarZone = Entity(Store, Guid.NewGuid(),
                new Zone("far", new ZoneBounds(100, 100, 110, 110), null));
            NearRegion = Entity(Store, Guid.NewGuid(),
                new WorldRegion("near region", new ZoneBounds(0, 0, 10, 10))
                {
                    Zones = [NearZone]
                });
            FarRegion = Entity(Store, Guid.NewGuid(),
                new WorldRegion("far region", new ZoneBounds(100, 100, 110, 110))
                {
                    Zones = [FarZone]
                });
            Player = Entity(Store, Guid.NewGuid(),
                new Location(new WorldPosition(5, 5)));
            Near = Entity(Store, Guid.NewGuid(),
                new Location(new WorldPosition(6, 6)));
            Far = Entity(Store, Guid.NewGuid(),
                new Location(new WorldPosition(105, 105)));
            Climate = Entity(Store, Guid.NewGuid(),
                new Climate(Season.Spring, WeatherKind.Clear));
        }

        public EntityStore Store { get; } = new();
        public EntityId NearZone { get; }
        public EntityId FarZone { get; }
        public EntityId NearRegion { get; }
        public EntityId FarRegion { get; }
        public EntityId Player { get; }
        public EntityId Near { get; }
        public EntityId Far { get; }
        public EntityId Climate { get; }

        public DynamicRegionStreamer Streamer(Func<EntityId?>? focusProvider = null)
            => new(Store, SessionCodecs.Build(),
                focusProvider: focusProvider ?? (() => Player), radiusCells: 12);

        public void AddNeedsAndVitals(EntityId id, Needs needs, int health)
        {
            Assert.True(Store.Add(id, needs).IsSuccess);
            Assert.True(Store.Add(id, new VitalAttributes(health)).IsSuccess);
        }

        public void AddCharacter(
            EntityId id,
            string name,
            SimulationInstant bornAt,
            int health = VitalAttributes.MaxHealth)
        {
            Assert.True(Store.Add(id, new CharacterIdentity(name, bornAt)).IsSuccess);
            Assert.True(Store.Add(id, new VitalAttributes(health)).IsSuccess);
        }

        private static EntityId Entity(
            EntityStore store,
            Guid id,
            params IEntityComponent[] components)
        {
            var entity = new EntityId(id);
            Assert.True(store.AddEntity(entity).IsSuccess);
            foreach (var component in components)
                Assert.True(store.AddComponent(entity, component.GetType(), component).IsSuccess);
            return entity;
        }
    }
}
