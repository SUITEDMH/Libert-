using System.Collections.Immutable;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Composition.Tests;

/// <summary>
/// Acceptance tests for the J06e vertical slice. The document is deliberately
/// synthetic: the shipped prehistory document is not changed by this slice.
/// </summary>
public sealed class J06eActivityTests
{
    private const string Document = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            {
              "id": "test.era.base",
              "category": "era",
              "parameters": {
                "interaction_reach_cells": { "value": 2, "min": 0, "max": 10 }
              }
            },
            { "id": "test.item.fruit", "category": "item", "era": "test.era.base" },
            { "id": "test.item.clay", "category": "item", "era": "test.era.base" },
            { "id": "test.item.wood", "category": "item", "era": "test.era.base" },
            {
              "id": "test.job.gatherer",
              "category": "job",
              "era": "test.era.base",
              "parameters": { "produces": { "value": "test.item.fruit" } }
            },
            {
              "id": "test.activity.assign",
              "category": "activity",
              "era": "test.era.base",
              "parameters": {
                "action": { "value": "assign_job" },
                "job": { "value": "test.job.gatherer" }
              }
            },
            {
              "id": "test.activity.harvest",
              "category": "activity",
              "era": "test.era.base",
              "parameters": {
                "action": { "value": "harvest" },
                "resource": { "value": "test.item.fruit" },
                "quantity": { "value": 1 }
              }
            },
            {
              "id": "test.activity.dig",
              "category": "activity",
              "era": "test.era.base",
              "parameters": {
                "action": { "value": "dig" },
                "resource": { "value": "test.item.clay" },
                "quantity": { "value": 1 }
              }
            },
            {
              "id": "test.activity.fell",
              "category": "activity",
              "era": "test.era.base",
              "parameters": {
                "action": { "value": "fell" },
                "resource": { "value": "test.item.wood" },
                "quantity": { "value": 1 }
              }
            },
            {
              "id": "test.activity.sort",
              "category": "activity",
              "era": "test.era.base",
              "parameters": { "action": { "value": "sort" } }
            },
            {
              "id": "test.activity.transport",
              "category": "activity",
              "era": "test.era.base",
              "parameters": { "action": { "value": "transport" } }
            }
          ]
        }
        """;

    [Theory]
    [InlineData("dig", ContentActivityAction.Dig)]
    [InlineData("fell", ContentActivityAction.Fell)]
    [InlineData("sort", ContentActivityAction.Sort)]
    [InlineData("transport", ContentActivityAction.Transport)]
    public void J06eActions_AreAcceptedByTheContentContract(
        string action, ContentActivityAction expected)
    {
        var catalog = Catalog();
        var parameters = ImmutableDictionary<string, ContentParameter>.Empty
            .Add("action", Text(action));
        if (action is "dig" or "fell")
        {
            parameters = parameters
                .Add("resource", Text(action == "dig" ? "test.item.clay" : "test.item.wood"))
                .Add("quantity", Number(1));
        }
        var entry = Activity("test.activity.test", parameters);

        var parsed = ContentActivityDefinition.FromEntry(entry, catalog.Version, catalog);

        Assert.True(parsed.IsSuccess, parsed.Error?.Message);
        Assert.Equal(expected, parsed.Value.Action);
    }

    [Fact]
    public void SortAndTransport_RefuseImplicitResourceOrQuantity()
    {
        var catalog = Catalog();
        var sort = ContentActivityDefinition.FromEntry(Activity(
            "test.activity.sort_bad",
            ImmutableDictionary<string, ContentParameter>.Empty
                .Add("action", Text("sort"))
                .Add("resource", Text("test.item.clay"))), catalog.Version, catalog);
        var transport = ContentActivityDefinition.FromEntry(Activity(
            "test.activity.transport_bad",
            ImmutableDictionary<string, ContentParameter>.Empty
                .Add("action", Text("transport"))
                .Add("quantity", Number(1))), catalog.Version, catalog);

        Assert.True(sort.IsFailure);
        Assert.Equal("content.invalid_parameter", sort.Error?.Code);
        Assert.True(transport.IsFailure);
        Assert.Equal("content.invalid_parameter", transport.Error?.Code);
        var transportResource = ContentActivityDefinition.FromEntry(Activity(
            "test.activity.transport_resource_bad",
            ImmutableDictionary<string, ContentParameter>.Empty
                .Add("action", Text("transport"))
                .Add("resource", Text("test.item.clay"))), catalog.Version, catalog);
        Assert.True(transportResource.IsFailure);
        Assert.Equal("content.invalid_parameter", transportResource.Error?.Code);
    }

    [Fact]
    public void DigAndFell_AreManualAndPreserveTheNodeStockTransaction()
    {
        var world = CreateWorld();
        var clayNode = Node(world.Store, "test.item.clay", 2, new WorldPosition(11, 10));
        var woodNode = Node(world.Store, "test.item.wood", 1, new WorldPosition(12, 10));

        var dug = Execute(world, "test.activity.dig", world.Actor, clayNode, 10);
        var felled = Execute(world, "test.activity.fell", world.Actor, woodNode, 11);

        Assert.Equal(ActivityResultStatus.Completed, dug.Status);
        Assert.Equal(ActivityResultStatus.Completed, felled.Status);
        Assert.Equal(1, world.Store.Get<ResourceNode>(clayNode).Value.Quantity);
        Assert.False(world.Store.Contains(woodNode));
        Assert.Equal(1, Stocks.Quantity(world.Store, world.Actor,
            ContentId.Parse("test.item.clay")).Value);
        Assert.Equal(1, Stocks.Quantity(world.Store, world.Actor,
            ContentId.Parse("test.item.wood")).Value);
        Assert.True(world.Store.Get<Occupation>(world.Actor).IsFailure);
    }

    [Fact]
    public void Harvest_KeepsItsJobRequirementAfterSharingExtraction()
    {
        var world = CreateWorld();
        var fruitNode = Node(world.Store, "test.item.fruit", 2, new WorldPosition(11, 10));
        var before = Capture(world.Store);

        var result = Execute(world, "test.activity.harvest", world.Actor, fruitNode, 10);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.job_required", result.Error?.Code);
        Assert.Equal(before, Capture(world.Store));
    }

    [Fact]
    public void Sort_UsesCanonicalIdsWithoutChangingQuantitiesAndIsIdempotent()
    {
        var world = CreateWorld();
        AddStock(world.Store, world.Actor, "test.item.wood", 2);
        AddStock(world.Store, world.Actor, "test.item.fruit", 3);
        AddStock(world.Store, world.Actor, "test.item.clay", 4);

        var sorted = Execute(world, "test.activity.sort", world.Actor, null, 10);

        Assert.Equal(ActivityResultStatus.Completed, sorted.Status);
        var lines = world.Store.Get<Stock>(world.Actor).Value.Lines;
        Assert.Equal(
            new[] { "test.item.clay", "test.item.fruit", "test.item.wood" },
            lines.Select(line => line.Resource.Value).ToArray());
        Assert.Equal(new long[] { 4, 3, 2 }, lines.Select(line => line.Quantity).ToArray());

        var version = world.Store.StateVersion;
        var again = Execute(world, "test.activity.sort", world.Actor, null, 11);
        Assert.Equal(ActivityResultStatus.Completed, again.Status);
        Assert.Equal(version, world.Store.StateVersion);
    }

    [Fact]
    public void Sort_RefusesMalformedStockWithoutMutation()
    {
        var world = CreateWorld();
        var corrupted = new Stock(ImmutableArray.Create(
            new StockLine(ContentId.Parse("test.item.fruit"), 1),
            new StockLine(ContentId.Parse("test.item.fruit"), 2)));
        Assert.True(world.Store.Set(world.Actor, corrupted).IsSuccess);
        var beforeVersion = world.Store.StateVersion;

        var result = Execute(world, "test.activity.sort", world.Actor, null, 10);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("economy.stock_invalid", result.Error?.Code);
        Assert.Equal(beforeVersion, world.Store.StateVersion);
        Assert.Same(corrupted, world.Store.Get<Stock>(world.Actor).Value);
    }

    [Fact]
    public void Transport_PicksUpFollowsAndDropsThroughPersistentComponents()
    {
        var world = CreateWorld();
        var charge = Object(world.Store, new WorldPosition(11, 10));

        var picked = Execute(world, "test.activity.transport", world.Actor, charge, 10);

        Assert.Equal(ActivityResultStatus.Completed, picked.Status);
        Assert.Equal(world.Actor, world.Store.Get<CarriedBy>(charge).Value.Carrier);
        Assert.Equal(new WorldPosition(10, 10),
            world.Store.Get<Location>(charge).Value.Position);

        Assert.True(world.Store.Set(world.Actor,
            new Location(new WorldPosition(20, 20))).IsSuccess);
        var followed = CarriedObjectInteractions.FollowCarrier(
            world.Store, world.Actor, charge);
        Assert.True(followed.IsSuccess, followed.Error?.Message);
        Assert.Equal(new WorldPosition(20, 20), followed.Value);
        Assert.Equal(new WorldPosition(20, 20),
            world.Store.Get<Location>(charge).Value.Position);

        var dropped = Execute(world, "test.activity.transport", world.Actor, charge, 11);
        Assert.Equal(ActivityResultStatus.Completed, dropped.Status);
        Assert.True(world.Store.Get<CarriedBy>(charge).IsFailure);
        Assert.Equal(new WorldPosition(20, 20),
            world.Store.Get<Location>(charge).Value.Position);
    }

    [Fact]
    public void Transport_OutOfReachIsRefusedWithoutMutation()
    {
        var world = CreateWorld();
        var charge = Object(world.Store, new WorldPosition(20, 20));
        var before = Capture(world.Store);

        var result = Execute(world, "test.activity.transport", world.Actor, charge, 10);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("world.out_of_reach", result.Error?.Code);
        Assert.Equal(before, Capture(world.Store));
        Assert.True(world.Store.Get<CarriedBy>(charge).IsFailure);
    }

    [Fact]
    public void Transport_AnotherCarrierIsRefusedWithoutMutation()
    {
        var world = CreateWorld();
        var charge = Object(world.Store, new WorldPosition(11, 10));
        Assert.True(world.Store.Set(charge, new CarriedBy(world.Other)).IsSuccess);
        var before = Capture(world.Store);

        var result = Execute(world, "test.activity.transport", world.Actor, charge, 10);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("world.carried_object_already_carried", result.Error?.Code);
        Assert.Equal(before, Capture(world.Store));
    }

    [Fact]
    public void NewActions_AreScheduledAndAppliedByTheDeferredRuntime()
    {
        var world = CreateWorld();
        AddStock(world.Store, world.Actor, "test.item.wood", 2);
        var clayNode = Node(world.Store, "test.item.clay", 3, new WorldPosition(11, 10));
        var woodNode = Node(world.Store, "test.item.wood", 2, new WorldPosition(12, 10));
        var charge = Object(world.Store, new WorldPosition(11, 10));
        var runtime = new ActivityRuntime(world.Store, world.Catalog);

        var dig = runtime.Schedule(Context(world, "test.activity.dig", world.Actor, clayNode, 10),
            SimulationDuration.Zero);
        var fell = runtime.Schedule(Context(world, "test.activity.fell", world.Actor, woodNode, 11),
            SimulationDuration.Zero);
        var sort = runtime.Schedule(Context(world, "test.activity.sort", world.Actor, null, 12),
            SimulationDuration.Zero);
        var transport = runtime.Schedule(Context(
            world, "test.activity.transport", world.Actor, charge, 13), SimulationDuration.Zero);

        Assert.True(dig.IsSuccess, dig.Error?.Message);
        Assert.True(fell.IsSuccess, fell.Error?.Message);
        Assert.True(sort.IsSuccess, sort.Error?.Message);
        Assert.True(transport.IsSuccess, transport.Error?.Message);
        Assert.Equal(ActivityRuntime.DigEffectId, dig.Value.EffectId);
        Assert.Equal(ActivityRuntime.FellEffectId, fell.Value.EffectId);
        Assert.Equal(ActivityRuntime.SortEffectId, sort.Value.EffectId);
        Assert.Equal(ActivityRuntime.TransportEffectId, transport.Value.EffectId);
        Assert.Equal(4, runtime.PendingCount);

        Assert.Equal(SystemExecutionStatus.Completed, runtime.Execute(Step(world.Session, 10)).Status);
        Assert.Equal(SystemExecutionStatus.Completed, runtime.Execute(Step(world.Session, 11)).Status);
        Assert.Equal(SystemExecutionStatus.Completed, runtime.Execute(Step(world.Session, 12)).Status);
        Assert.Equal(SystemExecutionStatus.Completed, runtime.Execute(Step(world.Session, 13)).Status);

        Assert.Equal(0, runtime.PendingCount);
        Assert.Equal(2, world.Store.Get<ResourceNode>(clayNode).Value.Quantity);
        Assert.Equal(1, world.Store.Get<ResourceNode>(woodNode).Value.Quantity);
        Assert.Equal(world.Actor, world.Store.Get<CarriedBy>(charge).Value.Carrier);
        Assert.Equal(
            new[] { "test.item.clay", "test.item.wood" },
            world.Store.Get<Stock>(world.Actor).Value.Lines
                .Select(line => line.Resource.Value).ToArray());
    }

    private static ContentCatalog Catalog()
    {
        var loaded = ContentCatalog.Load(Document);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var semantic = ContentSemanticValidator.Validate(loaded.Value);
        Assert.True(semantic.IsSuccess, semantic.Error?.Message);
        return loaded.Value;
    }

    private static ContentEntry Activity(
        string id,
        ImmutableDictionary<string, ContentParameter> parameters)
        => new(ContentId.Parse(id), ContentCategory.Activity,
            ContentId.Parse("test.era.base"), parameters, ImmutableArray<ContentId>.Empty);

    private static ContentParameter Text(string value)
        => new(null, value, null, null);

    private static ContentParameter Number(decimal value)
        => new(value, null, null, null);

    private static World CreateWorld()
    {
        var catalog = Catalog();
        var store = new EntityStore();
        var session = SessionId.New();
        var actor = CharacterFactory.Create(
            store, "Ada", new SimulationInstant(0)).Value;
        var other = CharacterFactory.Create(
            store, "Tor", new SimulationInstant(0)).Value;
        Assert.True(store.Set(actor, new Location(new WorldPosition(10, 10))).IsSuccess);
        Assert.True(store.Set(other, new Location(new WorldPosition(10, 11))).IsSuccess);
        return new World(store, catalog, session, actor, other);
    }

    private static EntityId Node(
        EntityStore store, string item, int quantity, WorldPosition position)
    {
        var id = store.Create().Value;
        Assert.True(store.Add(id, new ResourceNode(
            ContentId.Parse(item), quantity, quantity + 2)).IsSuccess);
        Assert.True(store.Set(id, new Location(position)).IsSuccess);
        return id;
    }

    private static EntityId Object(EntityStore store, WorldPosition position)
    {
        var id = store.Create().Value;
        Assert.True(store.Set(id, new Location(position)).IsSuccess);
        return id;
    }

    private static void AddStock(
        EntityStore store, EntityId actor, string item, long quantity)
        => Assert.True(Stocks.Add(store, actor, ContentId.Parse(item), quantity).IsSuccess);

    private static ActivityContext Context(
        World world, string id, EntityId actor, EntityId? target, long instant)
    {
        var entry = world.Catalog.Get(ContentId.Parse(id));
        Assert.True(entry.IsSuccess, entry.Error?.Message);
        return new ActivityContext(
            new ActivityDefinition(entry.Value.Id,
                entry.Value.Metadata?.Version ?? world.Catalog.Version),
            world.Session, actor, new SimulationInstant(instant), target);
    }

    private static ActivityResult Execute(
        World world, string id, EntityId actor, EntityId? target, long instant)
        => ContentActivityExecutor.Execute(world.Store, world.Catalog,
            Context(world, id, actor, target, instant));

    private static SimulationStepContext Step(SessionId session, long instant)
        => new(session, instant, new SimulationInstant(instant), new SimulationDuration(1));

    private static string Capture(EntityStore store)
        => new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState() ?? "empty";

    private sealed record World(
        EntityStore Store,
        ContentCatalog Catalog,
        SessionId Session,
        EntityId Actor,
        EntityId Other);
}
