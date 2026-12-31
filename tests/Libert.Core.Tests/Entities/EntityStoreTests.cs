using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Core.Tests.Entities;

public sealed class EntityStoreTests
{
    private sealed record HealthComponent(int Value) : IEntityComponent;
    private sealed record SpeedComponent(double Value) : IEntityComponent;

    [Fact]
    public void Create_ReturnsUniqueIdentifiers()
    {
        var store = new EntityStore();

        var first = store.Create();
        var second = store.Create();
        var third = store.Create();

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(third.IsSuccess);
        Assert.NotEqual(first.Value, second.Value);
        Assert.NotEqual(second.Value, third.Value);
        Assert.Equal(3, store.Count);
        Assert.True(store.Contains(first.Value));
        Assert.True(store.Contains(second.Value));
        Assert.True(store.Contains(third.Value));
    }

    [Fact]
    public void Create_WithADefinition_ReferencesIt()
    {
        var store = new EntityStore();

        var id = store.Create(ContentId.Parse("prehistory.spear"), 2);

        var info = store.GetEntity(id.Value);
        Assert.True(info.IsSuccess);
        Assert.Equal(ContentId.Parse("prehistory.spear"), info.Value.DefinitionId);
        Assert.Equal(2, info.Value.DefinitionVersion);
    }

    [Fact]
    public void Create_WithoutADefinition_StoresNoReference()
    {
        var store = new EntityStore();

        var info = store.GetEntity(store.Create().Value);

        Assert.True(info.IsSuccess);
        Assert.Null(info.Value.DefinitionId);
        Assert.Equal(0, info.Value.DefinitionVersion);
    }

    [Fact]
    public void Create_WithAVersionButNoDefinition_IsRefused()
    {
        var store = new EntityStore();

        var result = store.Create(definitionVersion: 1);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.invalid_state", result.Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Create_WithANegativeVersion_IsRefused()
    {
        var store = new EntityStore();

        var result = store.Create(ContentId.Parse("prehistory.spear"), -1);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.invalid_state", result.Error?.Code);
    }

    [Fact]
    public void Create_WithAnEmptyId_IsRefused()
    {
        var store = new EntityStore(() => new EntityId(Guid.Empty));

        var result = store.Create();

        Assert.True(result.IsFailure);
        Assert.Equal("entity.invalid_state", result.Error?.Code);
    }

    [Fact]
    public void Create_WithADuplicateId_IsRefused()
    {
        var fixedId = new EntityId(Guid.NewGuid());
        var store = new EntityStore(() => fixedId);
        Assert.True(store.Create().IsSuccess);

        var result = store.Create();

        Assert.True(result.IsFailure);
        Assert.Equal("entity.duplicate_id", result.Error?.Code);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Remove_UnknownEntity_IsRefused()
    {
        var store = new EntityStore();

        var result = store.Remove(new EntityId(Guid.NewGuid()));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.unknown", result.Error?.Code);
    }

    [Fact]
    public void Remove_ForgetsTheEntityAndItsComponents()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new HealthComponent(10)).IsSuccess);

        Assert.True(store.Remove(id).IsSuccess);

        Assert.False(store.Contains(id));
        Assert.Equal(0, store.Count);
        Assert.Equal("entity.unknown", store.GetEntity(id).Error?.Code);
        Assert.Equal("entity.unknown", store.Add(id, new HealthComponent(1)).Error?.Code);
        Assert.Empty(store.With<HealthComponent>());
    }

    [Fact]
    public void Add_UnknownEntity_IsRefused()
    {
        var store = new EntityStore();

        var result = store.Add(new EntityId(Guid.NewGuid()), new HealthComponent(1));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.unknown", result.Error?.Code);
    }

    [Fact]
    public void Add_TheSameComponentTwice_IsRefused()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new HealthComponent(10)).IsSuccess);

        var result = store.Add(id, new HealthComponent(20));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_exists", result.Error?.Code);
        Assert.Equal(10, store.Get<HealthComponent>(id).Value.Value);
    }

    [Fact]
    public void Add_ANullComponent_IsRefused()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        var result = store.Add<HealthComponent>(id, null!);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.invalid_state", result.Error?.Code);
    }

    [Fact]
    public void Get_ReturnsTheStoredComponent()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new HealthComponent(7)).IsSuccess);

        var result = store.Get<HealthComponent>(id);

        Assert.True(result.IsSuccess);
        Assert.Equal(7, result.Value.Value);
    }

    [Fact]
    public void Get_MissingComponent_IsRefused()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        var result = store.Get<HealthComponent>(id);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }

    [Fact]
    public void Set_ReplacesOrAddsTheComponent()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        Assert.True(store.Set(id, new HealthComponent(5)).IsSuccess);
        Assert.Equal(5, store.Get<HealthComponent>(id).Value.Value);

        Assert.True(store.Set(id, new HealthComponent(9)).IsSuccess);
        Assert.Equal(9, store.Get<HealthComponent>(id).Value.Value);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void RemoveComponent_DetachesOnlyThatComponent()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new HealthComponent(5)).IsSuccess);
        Assert.True(store.Add(id, new SpeedComponent(1.5)).IsSuccess);

        Assert.True(store.RemoveComponent<HealthComponent>(id).IsSuccess);

        Assert.Equal("entity.component_missing",
            store.Get<HealthComponent>(id).Error?.Code);
        Assert.Equal(1.5, store.Get<SpeedComponent>(id).Value.Value);
    }

    [Fact]
    public void RemoveComponent_MissingComponent_IsRefused()
    {
        var store = new EntityStore();
        var id = store.Create().Value;

        var result = store.RemoveComponent<HealthComponent>(id);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.component_missing", result.Error?.Code);
    }

    [Fact]
    public void ReorderCreation_FiltersArchivedIdsAndRefusesIncompleteOrders()
    {
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        var third = store.Create().Value;
        Assert.True(store.Remove(second).IsSuccess);

        var reordered = store.ReorderCreation([third, second, first]);

        Assert.True(reordered.IsSuccess, reordered.Error?.Message);
        Assert.Equal([third, first], store.All().ToArray());

        var before = store.All().ToArray();
        var incomplete = store.ReorderCreation([first]);
        Assert.True(incomplete.IsFailure);
        Assert.Equal("entity.invalid_state", incomplete.Error?.Code);
        Assert.Equal(before, store.All().ToArray());

        var duplicate = store.ReorderCreation([first, first, third]);
        Assert.True(duplicate.IsFailure);
        Assert.Equal(before, store.All().ToArray());
    }

    [Fact]
    public void ReorderCreation_WithDuplicateArchivedId_IsRefusedWithoutChangingOrder()
    {
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        var third = store.Create().Value;
        Assert.True(store.Remove(second).IsSuccess);
        var before = store.All().ToArray();

        var result = store.ReorderCreation([third, second, second, first]);

        Assert.True(result.IsFailure);
        Assert.Equal("entity.invalid_state", result.Error?.Code);
        Assert.Equal(before, store.All().ToArray());
    }

    [Fact]
    public void With_ReturnsHoldersInCreationOrderOnly()
    {
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        var third = store.Create().Value;
        var other = store.Create().Value;
        Assert.True(store.Add(first, new HealthComponent(1)).IsSuccess);
        Assert.True(store.Add(second, new HealthComponent(2)).IsSuccess);
        Assert.True(store.Add(third, new HealthComponent(3)).IsSuccess);
        Assert.True(store.Add(other, new SpeedComponent(1)).IsSuccess);

        Assert.Equal([first, second, third], store.With<HealthComponent>().ToArray());
        Assert.Equal([other], store.With<SpeedComponent>().ToArray());

        Assert.True(store.Remove(second).IsSuccess);
        Assert.Equal([first, third], store.With<HealthComponent>().ToArray());
    }

    [Fact]
    public void With_TracksMembershipChangesAndCreationOrder()
    {
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        Assert.Empty(store.With<HealthComponent>());

        // Set attaches a missing component as well as replacing an existing one.
        Assert.True(store.Set(first, new HealthComponent(1)).IsSuccess);
        Assert.Equal([first], store.With<HealthComponent>().ToArray());
        Assert.True(store.Set(first, new HealthComponent(2)).IsSuccess);
        Assert.Equal([first], store.With<HealthComponent>().ToArray());
        Assert.True(store.Set(second, new HealthComponent(3)).IsSuccess);
        Assert.Equal([first, second], store.With<HealthComponent>().ToArray());

        Assert.True(store.RemoveComponent<HealthComponent>(first).IsSuccess);
        Assert.Equal([second], store.With<HealthComponent>().ToArray());
        Assert.True(store.Add(first, new HealthComponent(4)).IsSuccess);
        Assert.Equal([first, second], store.With<HealthComponent>().ToArray());
        Assert.True(store.ReorderCreation([second, first]).IsSuccess);
        Assert.Equal([second, first], store.With<HealthComponent>().ToArray());
        Assert.True(store.Remove(second).IsSuccess);
        Assert.Equal([first], store.With<HealthComponent>().ToArray());
    }

    [Fact]
    public void GetComponents_ReturnsRawValuesAfterRepeatedStructSets()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Set(id, new HealthComponent(1)).IsSuccess);
        Assert.True(store.Set(id, new HealthComponent(2)).IsSuccess);

        var entry = Assert.Single(store.GetComponents(id).Value);
        Assert.Equal(typeof(HealthComponent), entry.Type);
        Assert.Equal(new HealthComponent(2), Assert.IsType<HealthComponent>(entry.Value));
        Assert.Equal(new HealthComponent(2), store.Get<HealthComponent>(id).Value);
    }

    [Fact]
    public void StateVersion_TracksSuccessfulMutationsAndIgnoresRefusals()
    {
        var store = new EntityStore();
        var previous = store.StateVersion;
        var id = store.Create().Value;
        Assert.True(store.StateVersion > previous);

        previous = store.StateVersion;
        Assert.True(store.Add(id, new HealthComponent(1)).IsSuccess);
        Assert.True(store.StateVersion > previous);

        previous = store.StateVersion;
        Assert.True(store.Set(id, new HealthComponent(2)).IsSuccess);
        Assert.True(store.StateVersion > previous);

        previous = store.StateVersion;
        Assert.True(store.RemoveComponent<HealthComponent>(id).IsSuccess);
        Assert.True(store.StateVersion > previous);

        previous = store.StateVersion;
        Assert.True(store.Add(id, new HealthComponent(3)).IsSuccess);
        Assert.True(store.StateVersion > previous);

        previous = store.StateVersion;
        Assert.True(store.ReorderCreation([id]).IsSuccess);
        Assert.True(store.StateVersion > previous);

        previous = store.StateVersion;
        Assert.True(store.Add(id, new HealthComponent(4)).IsFailure);
        Assert.True(store.Set(EntityId.New(), new HealthComponent(4)).IsFailure);
        Assert.Equal(previous, store.StateVersion);

        previous = store.StateVersion;
        Assert.True(store.Remove(id).IsSuccess);
        Assert.True(store.StateVersion > previous);

        previous = store.StateVersion;
        Assert.True(store.Remove(id).IsFailure);
        Assert.Equal(previous, store.StateVersion);
    }

    [Fact]
    public void ChangesSince_IsRepeatableForIndependentConsumers()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        var cursor = store.StateVersion;
        Assert.True(store.Set(id, new HealthComponent(1)).IsSuccess);

        var first = store.ChangesSince(cursor, out var complete);
        var second = store.ChangesSince(cursor, out var completeAgain);

        Assert.True(complete);
        Assert.True(completeAgain);
        var change = Assert.Single(first);
        Assert.Equal(id, change.Id!.Value);
        Assert.Equal(EntityStore.ChangeKind.EntityUpdated, change.Kind);
        Assert.Equal(first.Count, second.Count);

        cursor = store.StateVersion;
        Assert.True(store.ReorderCreation([id]).IsSuccess);
        var orderChange = Assert.Single(store.ChangesSince(cursor, out complete));
        Assert.True(complete);
        Assert.Equal(EntityStore.ChangeKind.OrderChanged, orderChange.Kind);
        Assert.Null(orderChange.Id);

        cursor = store.StateVersion;
        Assert.True(store.Set(EntityId.New(), new HealthComponent(2)).IsFailure);
        Assert.Empty(store.ChangesSince(cursor, out complete));
        Assert.True(complete);
    }

    [Fact]
    public void RemoveEntities_ValidatesTheWholeBatchBeforeCompactingOrder()
    {
        var store = new EntityStore();
        var first = store.Create().Value;
        var second = store.Create().Value;
        var third = store.Create().Value;
        var before = store.All().ToArray();
        var version = store.StateVersion;

        var refused = store.RemoveEntities([first, EntityId.New()]);

        Assert.True(refused.IsFailure);
        Assert.Equal(before, store.All().ToArray());
        Assert.Equal(version, store.StateVersion);

        Assert.True(store.RemoveEntities([first, third]).IsSuccess);
        Assert.Equal([second], store.All().ToArray());
        Assert.True(store.StateVersion > version);
        var changes = store.ChangesSince(version, out var complete);
        Assert.True(complete);
        Assert.Equal(2, changes.Count);
        Assert.All(changes, change => Assert.Equal(
            EntityStore.ChangeKind.EntityRemoved, change.Kind));
    }

    [Fact]
    public void ApplyEntityChanges_RefusalLeavesTheStoreUntouched()
    {
        var store = new EntityStore();
        var id = store.Create().Value;
        Assert.True(store.Add(id, new HealthComponent(1)).IsSuccess);
        var version = store.StateVersion;
        var order = store.All().ToArray();
        var updates = new List<(EntityInfo Info, IReadOnlyList<ComponentEntry> Components)>
        {
            (store.GetEntity(id).Value,
                [new ComponentEntry(typeof(HealthComponent), null!)])
        };

        var invalidComponent = store.ApplyEntityChanges([], updates, store.All());

        Assert.True(invalidComponent.IsFailure);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(order, store.All().ToArray());
        Assert.Equal(1, store.Get<HealthComponent>(id).Value.Value);

        updates = [
            (store.GetEntity(id).Value,
                [new ComponentEntry(typeof(HealthComponent), new HealthComponent(2))])
        ];
        var invalidOrder = store.ApplyEntityChanges([], updates, [id, id]);

        Assert.True(invalidOrder.IsFailure);
        Assert.Equal(version, store.StateVersion);
        Assert.Equal(order, store.All().ToArray());
        Assert.Equal(1, store.Get<HealthComponent>(id).Value.Value);
    }

    [Fact]
    public void ApplyEntityChanges_RecordsNewEntitiesAsAdded()
    {
        var store = new EntityStore();
        var existing = store.Create().Value;
        Assert.True(store.Add(existing, new HealthComponent(1)).IsSuccess);
        var added = EntityId.New();
        var cursor = store.StateVersion;
        var updates = new List<(EntityInfo Info, IReadOnlyList<ComponentEntry> Components)>
        {
            (store.GetEntity(existing).Value,
                [new ComponentEntry(typeof(HealthComponent), new HealthComponent(2))]),
            (new EntityInfo(added, null, 0),
                [new ComponentEntry(typeof(HealthComponent), new HealthComponent(3))])
        };
        var order = store.All().Concat([added]).ToArray();

        Assert.True(store.ApplyEntityChanges([], updates, order).IsSuccess);

        var changes = store.ChangesSince(cursor, out var complete);
        Assert.True(complete);
        Assert.Contains(changes, change => change.Id == existing
            && change.Kind == EntityStore.ChangeKind.EntityUpdated);
        Assert.Contains(changes, change => change.Id == added
            && change.Kind == EntityStore.ChangeKind.EntityAdded);
    }

    [Fact]
    public void ChangesSince_AfterTrimDoesNotTrustAPartialBatch()
    {
        var store = new EntityStore();
        var ids = new List<EntityId>(EntityStore.ChangeHistoryLimit + 808);
        for (var index = 0; index < EntityStore.ChangeHistoryLimit + 808; index++)
            ids.Add(store.Create().Value);
        Assert.True(store.Add(ids[0], new HealthComponent(0)).IsSuccess);

        // Reach the trim threshold with individual versions, leaving exactly
        // ChangeHistoryLimit entries before one large atomic removal batch.
        var individualMutations = EntityStore.ChangeHistoryLimit * 2 + 1
            - store.StateVersion;
        for (var index = 0; index < individualMutations; index++)
            Assert.True(store.Set(ids[0], new HealthComponent(index + 1)).IsSuccess);
        Assert.Equal(EntityStore.ChangeHistoryLimit * 2 + 1, store.StateVersion);

        var beforeBatch = store.StateVersion;
        Assert.True(store.RemoveEntities(ids).IsSuccess);
        var batchVersion = store.StateVersion;

        var partial = store.ChangesSince(beforeBatch, out var partialComplete);
        Assert.False(partialComplete);
        Assert.NotEmpty(partial);

        var current = store.ChangesSince(batchVersion, out var currentComplete);
        Assert.True(currentComplete);
        Assert.Empty(current);
    }
}
