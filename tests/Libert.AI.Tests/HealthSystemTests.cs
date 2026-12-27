using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.AI.Tests;

public sealed class HealthSystemTests
{
    [Fact]
    public void Execute_LosesOneHealthWhenStarvingOrExhausted()
    {
        var store = new EntityStore();
        var starving = store.Create().Value;
        var exhausted = store.Create().Value;
        var both = store.Create().Value;
        Assert.True(store.Set(starving,
            new VitalAttributes(80)).IsSuccess);
        Assert.True(store.Set(starving,
            new Needs(Needs.MaxValue, 50)).IsSuccess);
        Assert.True(store.Set(exhausted,
            new VitalAttributes(80)).IsSuccess);
        Assert.True(store.Set(exhausted,
            new Needs(50, 0)).IsSuccess);
        Assert.True(store.Set(both,
            new VitalAttributes(80)).IsSuccess);
        Assert.True(store.Set(both,
            new Needs(Needs.MaxValue, 0)).IsSuccess);
        var system = new HealthSystem(store);

        var result = system.Execute(default);

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(79, store.Get<VitalAttributes>(starving).Value.Health);
        Assert.Equal(79, store.Get<VitalAttributes>(exhausted).Value.Health);
        // Both stresses at once still cost only one point per run.
        Assert.Equal(79, store.Get<VitalAttributes>(both).Value.Health);
    }

    [Fact]
    public void Execute_RecoversHealthUnderNoStress()
    {
        var store = new EntityStore();
        var wounded = store.Create().Value;
        var whole = store.Create().Value;
        Assert.True(store.Set(wounded,
            new VitalAttributes(50)).IsSuccess);
        Assert.True(store.Set(wounded, Needs.Fresh).IsSuccess);
        Assert.True(store.Set(whole,
            new VitalAttributes(VitalAttributes.MaxHealth)).IsSuccess);
        Assert.True(store.Set(whole, Needs.Fresh).IsSuccess);
        var system = new HealthSystem(store);

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(default).Status);

        Assert.Equal(51, store.Get<VitalAttributes>(wounded).Value.Health);
        Assert.Equal(VitalAttributes.MaxHealth,
            store.Get<VitalAttributes>(whole).Value.Health);
    }

    [Fact]
    public void Execute_ClampsAtTheBounds()
    {
        var store = new EntityStore();
        var lastPoint = store.Create().Value;
        var dying = store.Create().Value;
        Assert.True(store.Set(lastPoint,
            new VitalAttributes(1)).IsSuccess);
        Assert.True(store.Set(lastPoint,
            new Needs(Needs.MaxValue, 50)).IsSuccess);
        Assert.True(store.Set(dying,
            new VitalAttributes(0)).IsSuccess);
        Assert.True(store.Set(dying,
            new Needs(Needs.MaxValue, 50)).IsSuccess);
        var system = new HealthSystem(store);

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(default).Status);

        Assert.Equal(0, store.Get<VitalAttributes>(lastPoint).Value.Health);
        Assert.Equal(0, store.Get<VitalAttributes>(dying).Value.Health);
    }

    [Fact]
    public void Execute_TreatsACharacterWithoutNeedsAsUnstressed()
    {
        var store = new EntityStore();
        var bare = store.Create().Value;
        Assert.True(store.Set(bare,
            new VitalAttributes(50)).IsSuccess);
        var system = new HealthSystem(store);

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(default).Status);

        Assert.Equal(51, store.Get<VitalAttributes>(bare).Value.Health);
    }

    [Fact]
    public void Execute_LeavesCharactersWithoutVitalsUntouched()
    {
        var store = new EntityStore();
        var needsWithoutVitals = store.Create().Value;
        Assert.True(store.Set(needsWithoutVitals,
            new Needs(Needs.MaxValue, 0)).IsSuccess);
        var system = new HealthSystem(store);

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(default).Status);

        Assert.Equal(new Needs(Needs.MaxValue, 0),
            store.Get<Needs>(needsWithoutVitals).Value);
        Assert.Equal("entity.component_missing",
            store.Get<VitalAttributes>(needsWithoutVitals).Error?.Code);
    }

    [Fact]
    public void Execute_WithAnEmptyStore_Succeeds()
    {
        var system = new HealthSystem(new EntityStore());

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(default).Status);
    }

    [Fact]
    public void Execute_ARecordedDeath_NeverRecovers()
    {
        var store = new EntityStore();
        // A full, unstressed corpse: without the life-cycle guard the
        // coupling would raise it from0 back to1 on this very run.
        var dead = CharacterFactory.Create(store, "Gone",
            new SimulationInstant(0), health: 0).Value;
        Assert.True(store.Set(dead, new Needs(0, 100)).IsSuccess);
        Assert.True(History.Add(store, dead, new SimulationInstant(0),
            AgingSystem.DeathKind).IsSuccess);
        var system = new HealthSystem(store);

        var result = system.Execute(default);

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(0, store.Get<VitalAttributes>(dead).Value.Health);
    }

    [Fact]
    public void Descriptor_DeclaresTheNeedsSystemAsItsDependency()
    {
        var system = new HealthSystem(new EntityStore());

        Assert.Equal(ContentId.Parse("ai.health"), system.Descriptor.Id);
        Assert.Equal(1, system.Descriptor.ContractVersion);
        Assert.Equal(new SimulationDuration(TimeSpan.TicksPerSecond),
            system.Descriptor.Interval);
        Assert.Equal(new[] { ContentId.Parse("ai.needs") },
            system.Descriptor.Dependencies.ToArray());
        Assert.False(system.Descriptor.IsCritical);
        Assert.True(system.Descriptor.AllowMissingFromLegacyCapture);
    }
}
