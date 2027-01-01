using System.Collections.Immutable;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Economy;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Xunit;

namespace Libert.Composition.Tests;

public sealed class ContentActivityExecutorTests
{
    private const string Document = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            { "id": "test.item.fruit", "category": "item" },
            {
              "id": "test.job.gatherer",
              "category": "job",
              "parameters": { "produces": { "value": "test.item.fruit" } }
            },
            {
              "id": "test.activity.harvest",
              "category": "activity",
              "parameters": {
                "action": { "value": "harvest" },
                "resource": { "value": "test.item.fruit" },
                "quantity": { "value": 1 }
              }
            },
            {
              "id": "test.activity.assign",
              "category": "activity",
              "parameters": {
                "action": { "value": "assign_job" },
                "job": { "value": "test.job.gatherer" }
              }
            },
            {
              "id": "test.activity.stock",
              "category": "activity",
              "parameters": {
                "action": { "value": "add_stock" },
                "resource": { "value": "test.item.fruit" },
                "quantity": { "value": 2 }
              }
            },
            {
              "id": "test.activity.harvest_many",
              "category": "activity",
              "parameters": {
                "action": { "value": "harvest" },
                "resource": { "value": "test.item.fruit" },
                "quantity": { "value": 2 }
              }
            }
          ]
        }
        """;

    [Fact]
    public void Harvest_WithMatchingJobAndNode_TransfersExactlyTheDeclaredQuantity()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var node = Node(store, 3);
        AssignJob(store, actor, catalog);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.harvest", actor, node, 10));

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Equal(2, NodeQuantity(store, node));
        Assert.Equal(1, Stocks.Quantity(store, actor,
            ContentId.Parse("test.item.fruit")).Value);
        Assert.Equal(1, store.Get<CareerProgress>(actor).Value.XpFor(
            ContentId.Parse("test.job.gatherer")));
        var executed = Assert.IsType<ContentActivityExecuted>(Assert.Single(result.Events));
        Assert.Equal(ContentActivityAction.Harvest, executed.Action);
        Assert.Equal(actor, executed.Actor);
        Assert.Equal(node, executed.Target);
    }

    [Fact]
    public void Harvest_EmptyingNode_CommitsRemovalAndStockInOneTransition()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var node = Node(store, 1);
        var other = Character(store);
        Assert.True(store.Add(other, new PlayerCharacter()).IsSuccess);
        AssignJob(store, actor, catalog);
        var beforeVersion = store.StateVersion;
        var beforeOtherPlayerVersion = store.GetComponentVersion(typeof(PlayerCharacter));

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.harvest", actor, node, 10));

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.False(store.Contains(node));
        Assert.Equal(1, Stocks.Quantity(store, actor,
            ContentId.Parse("test.item.fruit")).Value);
        Assert.True(store.Contains(other));
        Assert.Equal(beforeVersion + 1, store.StateVersion);
        Assert.Equal(beforeOtherPlayerVersion,
            store.GetComponentVersion(typeof(PlayerCharacter)));
    }

    [Fact]
    public void Harvest_WhenCareerValidationFails_RollsBackTheHarvest()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var node = Node(store, 3);
        AssignJob(store, actor, catalog);
        var job = ContentId.Parse("test.job.gatherer");
        var corrupted = new CareerProgress(ImmutableArray.Create(
            new CareerExperience(job, 1), new CareerExperience(job, 2)));
        Assert.True(store.Add(actor, corrupted).IsSuccess);
        var beforeVersion = store.StateVersion;
        var beforeQuantity = NodeQuantity(store, node);
        var beforeStock = Stocks.Quantity(store, actor,
            ContentId.Parse("test.item.fruit")).Value;

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.harvest", actor, node, 10));

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("character.career_invalid", result.Error?.Code);
        Assert.Equal(beforeQuantity, NodeQuantity(store, node));
        Assert.Equal(beforeStock, Stocks.Quantity(store, actor,
            ContentId.Parse("test.item.fruit")).Value);
        Assert.Equal(beforeVersion, store.StateVersion);
        Assert.Same(corrupted, store.Get<CareerProgress>(actor).Value);
    }

    [Fact]
    public void AssignJob_RecordsOccupationAndHistoryThroughTheContentDefinition()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.assign", actor, null, 10));

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Equal(ContentId.Parse("test.job.gatherer"),
            store.Get<Occupation>(actor).Value.Job);
        Assert.Single(History.Entries(store, actor).Value);
    }

    [Fact]
    public void AddStock_UsesTheQuantityDeclaredByTheActivity()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.stock", actor, null, 10));

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Equal(2, Stocks.Quantity(store, actor,
            ContentId.Parse("test.item.fruit")).Value);
    }

    [Fact]
    public void Harvest_WithoutAnOccupation_IsRefusedWithoutChangingTheNode()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var node = Node(store, 3);
        var before = Capture(store);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.harvest", actor, node, 10));

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.job_required", result.Error?.Code);
        Assert.Equal(before, Capture(store));
    }

    [Fact]
    public void Harvest_WithTheWrongProductionJob_IsRefusedWithoutChangingAnything()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var node = Node(store, 3);
        store.Set(actor, new Occupation(ContentId.Parse("test.job.other")));
        var before = Capture(store);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.harvest", actor, node, 10));

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.job_unknown", result.Error?.Code);
        Assert.Equal(before, Capture(store));
    }

    [Fact]
    public void Harvest_WithInsufficientQuantity_IsRefusedWithoutChangingAnything()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var node = Node(store, 1);
        AssignJob(store, actor, catalog);
        var before = Capture(store);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.harvest_many", actor, node, 10));

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("economy.depleted", result.Error?.Code);
        Assert.Equal(before, Capture(store));
    }

    [Fact]
    public void AssignJob_BeforeBirth_IsRefusedWithoutOccupationOrHistory()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store, bornAt: 20);
        var before = Capture(store);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.assign", actor, null, 10));

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("history.before_birth", result.Error?.Code);
        Assert.Equal(before, Capture(store));
        Assert.True(store.Get<Occupation>(actor).IsFailure);
        Assert.Empty(History.Entries(store, actor).Value);
    }

    [Fact]
    public void Execute_WithAnWrongDefinitionVersion_IsRefusedWithoutMutation()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var before = Capture(store);
        var definition = new ActivityDefinition(
            ContentId.Parse("test.activity.stock"), 99);
        var context = new ActivityContext(definition, SessionId.New(), actor,
            new SimulationInstant(10));

        var result = ContentActivityExecutor.Execute(store, catalog, context);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.version_mismatch", result.Error?.Code);
        Assert.Equal(before, Capture(store));
    }

    [Fact]
    public void Execute_WithAnUnknownActor_IsRefused()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var before = Capture(store);

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.stock", EntityId.New(), null, 10));

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("entity.unknown", result.Error?.Code);
        Assert.Equal(before, Capture(store));
    }

    [Fact]
    public void AssignJob_WhenHistoryIsInvalid_RefusesWithoutOccupationOrMutation()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var actor = Character(store);
        var corruptedHistory = new LifeHistory(default);
        Assert.True(store.Add(actor, corruptedHistory).IsSuccess);
        var beforeVersion = store.StateVersion;
        var beforeOccupationVersion = store.GetComponentVersion(typeof(Occupation));
        var beforeHistoryVersion = store.GetComponentVersion(typeof(LifeHistory));
        var beforeOrder = store.All().ToArray();

        var result = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.assign", actor, null, 10));

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("character.history_invalid", result.Error?.Code);
        Assert.True(store.Get<Occupation>(actor).IsFailure);
        Assert.Same(corruptedHistory, store.Get<LifeHistory>(actor).Value);
        Assert.Equal(beforeOrder, store.All().ToArray());
        Assert.Equal(beforeVersion, store.StateVersion);
        Assert.Equal(beforeOccupationVersion, store.GetComponentVersion(typeof(Occupation)));
        Assert.Equal(beforeHistoryVersion, store.GetComponentVersion(typeof(LifeHistory)));
    }

    private static ContentCatalog Catalog()
    {
        var loaded = ContentCatalog.Load(Document);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var semantic = ContentSemanticValidator.Validate(loaded.Value);
        Assert.True(semantic.IsSuccess, semantic.Error?.Message);
        return loaded.Value;
    }

    private static ActivityContext Context(
        ContentCatalog catalog,
        string id,
        EntityId actor,
        EntityId? target,
        long instant)
    {
        var entry = catalog.Get(ContentId.Parse(id));
        Assert.True(entry.IsSuccess, entry.Error?.Message);
        var version = entry.Value.Metadata?.Version ?? catalog.Version;
        return new ActivityContext(
            new ActivityDefinition(entry.Value.Id, version),
            SessionId.New(), actor, new SimulationInstant(instant), target);
    }

    private static EntityId Character(EntityStore store, long bornAt = 0)
        => CharacterFactory.Create(store, "Ada", new SimulationInstant(bornAt)).Value;

    private static EntityId Node(EntityStore store, int quantity)
    {
        var id = store.Create().Value;
        Assert.True(store.Add(id, new ResourceNode(
            ContentId.Parse("test.item.fruit"), quantity, quantity)).IsSuccess);
        return id;
    }

    private static void AssignJob(EntityStore store, EntityId actor, ContentCatalog catalog)
    {
        var assigned = ContentActivityExecutor.Execute(store, catalog, Context(
            catalog, "test.activity.assign", actor, null, 1));
        Assert.Equal(ActivityResultStatus.Completed, assigned.Status);
    }

    private static int NodeQuantity(EntityStore store, EntityId node)
        => store.Get<ResourceNode>(node).Value.Quantity;

    private static string Capture(EntityStore store)
        => new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState() ?? "empty";
}
