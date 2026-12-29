using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class WorldResourceRestoreTests
{
    [Fact]
    public void ResourceNode_RoundTripsWithItsPositionQuantityAndCapacity()
    {
        var source = new EntityStore();
        var definition = ContentId.Parse("neolithique.resource.flint_test");
        var id = source.Create(definition, 1).Value;
        Assert.True(source.Set(id, new Location(new WorldPosition(60, 60))).IsSuccess);
        Assert.True(source.Set(id, new ResourceNode(
            ContentId.Parse("neolithique.item.flint"), 2, 4)).IsSuccess);
        var saved = new EntityStoreSystem(source, SessionCodecs.Build()).CaptureState();

        var restored = new EntityStore();
        var restoredSystem = new EntityStoreSystem(restored, SessionCodecs.Build());
        Assert.True(restoredSystem.RestoreState(saved).IsSuccess);

        Assert.Equal(new Location(new WorldPosition(60, 60)),
            restored.Get<Location>(id).Value);
        Assert.Equal(new ResourceNode(ContentId.Parse("neolithique.item.flint"), 2, 4),
            restored.Get<ResourceNode>(id).Value);
        Assert.Equal(definition, restored.GetEntity(id).Value.DefinitionId);
        Assert.Equal(saved, restoredSystem.CaptureState());
    }

    [Fact]
    public void EmptiedResourceStaysAbsentAfterRestore()
    {
        var source = new EntityStore();
        var id = source.Create(ContentId.Parse("neolithique.resource.flint_test"), 1).Value;
        Assert.True(source.Set(id, new Location(new WorldPosition(60, 60))).IsSuccess);
        Assert.True(source.Set(id, new ResourceNode(
            ContentId.Parse("neolithique.item.flint"), 1, 4)).IsSuccess);
        Assert.True(source.Remove(id).IsSuccess);
        var saved = new EntityStoreSystem(source, SessionCodecs.Build()).CaptureState();

        var restored = new EntityStore();
        var restoredSystem = new EntityStoreSystem(restored, SessionCodecs.Build());
        Assert.True(restoredSystem.RestoreState(saved).IsSuccess);

        Assert.False(restored.Contains(id));
        Assert.Empty(restored.With<ResourceNode>());
    }
}
