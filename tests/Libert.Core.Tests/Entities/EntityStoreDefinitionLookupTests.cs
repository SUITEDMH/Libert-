using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Core.Tests.Entities;

public sealed class EntityStoreDefinitionLookupTests
{
    [Fact]
    public void FindUniqueByDefinition_TracksUniqueMissingAndAmbiguousTargets()
    {
        var store = new EntityStore();
        var targetDefinition = ContentId.Parse("test.relation_target");
        var otherDefinition = ContentId.Parse("test.other_target");
        var first = store.Create(targetDefinition).Value;

        Assert.Equal(first, store.FindUniqueByDefinition(targetDefinition));
        Assert.Null(store.FindUniqueByDefinition(otherDefinition));
        Assert.Null(store.FindUniqueByDefinition(default));

        // The second call must not reuse the old unique result after a mutation.
        var second = store.Create(targetDefinition).Value;
        Assert.Null(store.FindUniqueByDefinition(targetDefinition));

        Assert.True(store.Remove(second).IsSuccess);
        Assert.Equal(first, store.FindUniqueByDefinition(targetDefinition));

        Assert.True(store.Remove(first).IsSuccess);
        Assert.Null(store.FindUniqueByDefinition(targetDefinition));
    }

    [Fact]
    public void FindUniqueByDefinition_InvalidatesAfterAnAtomicDefinitionUpdate()
    {
        var store = new EntityStore();
        var oldDefinition = ContentId.Parse("test.old_target");
        var newDefinition = ContentId.Parse("test.new_target");
        var id = store.Create(oldDefinition).Value;
        Assert.Equal(id, store.FindUniqueByDefinition(oldDefinition));

        var order = store.All();
        var updates = new List<(EntityInfo Info, IReadOnlyList<ComponentEntry> Components)>
        {
            (new EntityInfo(id, newDefinition, 0), Array.Empty<ComponentEntry>())
        };
        Assert.True(store.ApplyEntityChanges([], updates, order).IsSuccess);

        Assert.Null(store.FindUniqueByDefinition(oldDefinition));
        Assert.Equal(id, store.FindUniqueByDefinition(newDefinition));
    }
}
