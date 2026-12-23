using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Simulation.Randomness;

namespace Libert.Simulation.Tests.Randomness;

public sealed class EntityIdFactoryTests
{
    [Fact]
    public void Factory_FromTheSameSeed_GivesTheSameIds()
    {
        var first = new SimulationRandomness(42);
        first.StartSession();
        var second = new SimulationRandomness(42);
        second.StartSession();

        var firstIds = DrawIds(first, 5);
        var secondIds = DrawIds(second, 5);

        Assert.Equal(firstIds, secondIds);
        Assert.All(firstIds, id => Assert.False(id.IsEmpty));
        Assert.Equal(firstIds.Distinct().Count(), firstIds.Length);
    }

    [Fact]
    public void Factory_AfterARestore_ContinuesTheIdSequence()
    {
        var source = new SimulationRandomness(42);
        source.StartSession();
        var sourceStore = new EntityStore(source.CreateEntityIdFactory());
        Assert.True(sourceStore.Create().IsSuccess);
        Assert.True(sourceStore.Create().IsSuccess);
        Assert.True(sourceStore.Create().IsSuccess);
        var capture = source.CaptureState();
        Assert.True(capture.IsSuccess);
        var nextSourceId = source.CreateEntityIdFactory()();

        var restored = new SimulationRandomness();
        Assert.True(restored.RestoreState(capture.Value).IsSuccess);
        var restoredStore = new EntityStore(restored.CreateEntityIdFactory());

        Assert.Equal(nextSourceId, restoredStore.Create().Value);
    }

    [Fact]
    public void Factory_DrawnBeforeTheSessionStarts_IsRefused()
    {
        var randomness = new SimulationRandomness();
        var factory = randomness.CreateEntityIdFactory();

        // The factory may be built before the session starts; the first draw
        // is what refuses.
        Assert.Throws<InvalidOperationException>(() => factory());
    }

    private static EntityId[] DrawIds(SimulationRandomness randomness, int count)
    {
        var store = new EntityStore(randomness.CreateEntityIdFactory());
        var ids = new EntityId[count];
        for (var index = 0; index < count; index++)
        {
            var result = store.Create();
            Assert.True(result.IsSuccess);
            ids[index] = result.Value;
        }

        return ids;
    }
}
