using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.AI.Tests;

public sealed class NeedsSystemTests
{
    [Fact]
    public void Execute_UpdatesEveryCharacterThatHasNeeds()
    {
        var store = new EntityStore();
        var hungry = store.Create().Value;
        var steady = store.Create().Value;
        var withoutNeeds = store.Create().Value;
        Assert.True(store.Set(hungry, Needs.Fresh).IsSuccess);
        Assert.True(store.Set(steady, new Needs(50, 50)).IsSuccess);
        var system = new NeedsSystem(store);

        var result = system.Execute(default);

        Assert.Equal(SystemExecutionStatus.Completed, result.Status);
        Assert.Equal(new Needs(1, 99), store.Get<Needs>(hungry).Value);
        Assert.Equal(new Needs(51, 49), store.Get<Needs>(steady).Value);
        Assert.Equal("entity.component_missing",
            store.Get<Needs>(withoutNeeds).Error?.Code);
    }

    [Fact]
    public void Execute_ClampsAtTheBounds()
    {
        var store = new EntityStore();
        var starving = store.Create().Value;
        var exhausted = store.Create().Value;
        var lastStretch = store.Create().Value;
        Assert.True(store.Set(starving, new Needs(100, 100)).IsSuccess);
        Assert.True(store.Set(exhausted, new Needs(0, 0)).IsSuccess);
        Assert.True(store.Set(lastStretch, new Needs(99, 1)).IsSuccess);
        var system = new NeedsSystem(store);

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(default).Status);

        Assert.Equal(new Needs(100, 99), store.Get<Needs>(starving).Value);
        Assert.Equal(new Needs(1, 0), store.Get<Needs>(exhausted).Value);
        Assert.Equal(new Needs(100, 0), store.Get<Needs>(lastStretch).Value);
    }

    [Fact]
    public void Execute_WithAnEmptyStore_Succeeds()
    {
        var system = new NeedsSystem(new EntityStore());

        Assert.Equal(SystemExecutionStatus.Completed,
            system.Execute(default).Status);
    }

    [Fact]
    public void Descriptor_DeclaresTheAiNeedsSystemOnASecondCadence()
    {
        var system = new NeedsSystem(new EntityStore());

        Assert.Equal(ContentId.Parse("ai.needs"), system.Descriptor.Id);
        Assert.Equal(1, system.Descriptor.ContractVersion);
        Assert.Equal(new SimulationDuration(TimeSpan.TicksPerSecond),
            system.Descriptor.Interval);
        Assert.False(system.Descriptor.IsCritical);
    }
}
