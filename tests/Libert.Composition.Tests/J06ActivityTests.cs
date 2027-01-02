using System.Collections.Immutable;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Systems;
using Libert.World;
using Xunit;

namespace Libert.Composition.Tests;

/// <summary>Vertical-slice tests for the seven J06 verbs added after J06e.</summary>
public sealed class J06ActivityTests
{
    private const string Document = """
        {
          "version": 1,
          "date": "2026-12-30",
          "contents": [
            {
              "id": "test.era.base", "category": "era",
              "parameters": { "interaction_reach_cells": { "value": 3, "min": 0, "max": 10 } }
            },
            { "id": "test.item.fruit", "category": "item", "era": "test.era.base",
              "parameters": { "state": { "value": "utilisable" }, "quality": { "value": 70 } } },
            { "id": "test.item.wood", "category": "item", "era": "test.era.base",
              "parameters": { "state": { "value": "utilisable" }, "quality": { "value": 50 } } },
            { "id": "test.item.bone", "category": "item", "era": "test.era.base" },
            { "id": "test.item.fat", "category": "item", "era": "test.era.base" },
            { "id": "test.item.marrow", "category": "item", "era": "test.era.base" },
            { "id": "test.item.treated_bone", "category": "item", "era": "test.era.base" },
            { "id": "test.item.prey", "category": "item", "era": "test.era.base" },
            { "id": "test.item.fallen_prey", "category": "item", "era": "test.era.base" },
            { "id": "test.item.fish", "category": "item", "era": "test.era.base" },
            { "id": "test.item.meat", "category": "item", "era": "test.era.base" },
            { "id": "test.item.hide", "category": "item", "era": "test.era.base" },
            { "id": "test.item.bait", "category": "item", "era": "test.era.base" },
            { "id": "test.item.spear", "category": "item", "era": "test.era.base" },
            { "id": "test.item.rod", "category": "item", "era": "test.era.base" },
            { "id": "test.item.trap", "category": "item", "era": "test.era.base" },
            { "id": "test.item.degraded_meat", "category": "item", "era": "test.era.base",
              "parameters": { "state": { "value": "degrade" }, "quality": { "value": 20 } } },
            {
              "id": "test.job.collector", "category": "job", "era": "test.era.base",
              "parameters": { "produces_any": { "value": 1 } }
            },
            {
              "id": "test.job.gatherer", "category": "job", "era": "test.era.base",
              "parameters": { "produces": { "value": "test.item.fruit" } }
            },
            {
              "id": "test.activity.assign_collector", "category": "activity", "era": "test.era.base",
              "parameters": { "action": { "value": "assign_job" }, "job": { "value": "test.job.collector" } }
            },
            {
              "id": "test.activity.assign_gatherer", "category": "activity", "era": "test.era.base",
              "parameters": { "action": { "value": "assign_job" }, "job": { "value": "test.job.gatherer" } }
            },
            {
              "id": "test.activity.harvest", "category": "activity", "era": "test.era.base",
              "parameters": { "action": { "value": "harvest" }, "resource": { "value": "test.item.fruit" }, "quantity": { "value": 1 } }
            },
            {
              "id": "test.activity.harvest_wood", "category": "activity", "era": "test.era.base",
              "parameters": { "action": { "value": "harvest" }, "resource": { "value": "test.item.wood" }, "quantity": { "value": 1 } }
            },
            {
              "id": "test.activity.extract", "category": "activity", "era": "test.era.base",
              "parameters": {
                "action": { "value": "extraire" }, "resource": { "value": "test.item.bone" }, "quantity": { "value": 1 },
                "output": { "value": "test.item.fat" }, "output_quantity": { "value": 1 },
                "byproduct": { "value": "test.item.marrow" }, "byproduct_quantity": { "value": 1 },
                "remainder": { "value": "test.item.treated_bone" }, "remainder_quantity": { "value": 1 }
              }
            },
            {
              "id": "test.activity.hunt", "category": "activity", "era": "test.era.base",
              "parameters": {
                "action": { "value": "abattre_proie" }, "resource": { "value": "test.item.prey" }, "quantity": { "value": 1 },
                "remainder": { "value": "test.item.fallen_prey" }, "remainder_quantity": { "value": 1 },
                "tool": { "value": "test.item.spear" }, "consumable": { "value": "test.item.bait" },
                "success_chance": { "value": 1 }
              }
            },
            {
              "id": "test.activity.hunt_fail", "category": "activity", "era": "test.era.base",
              "parameters": {
                "action": { "value": "abattre_proie" }, "resource": { "value": "test.item.prey" }, "quantity": { "value": 1 },
                "remainder": { "value": "test.item.fallen_prey" }, "remainder_quantity": { "value": 1 },
                "tool": { "value": "test.item.spear" }, "consumable": { "value": "test.item.bait" },
                "success_chance": { "value": 0 }
              }
            },
            {
              "id": "test.activity.hunt_replay", "category": "activity", "era": "test.era.base",
              "parameters": {
                "action": { "value": "abattre_proie" }, "resource": { "value": "test.item.prey" }, "quantity": { "value": 1 },
                "remainder": { "value": "test.item.fallen_prey" }, "remainder_quantity": { "value": 1 },
                "tool": { "value": "test.item.spear" }, "consumable": { "value": "test.item.bait" },
                "success_chance": { "value": 0.5 }
              }
            },
            {
              "id": "test.activity.fish", "category": "activity", "era": "test.era.base",
              "parameters": {
                "action": { "value": "pecher" }, "resource": { "value": "test.item.fish" }, "quantity": { "value": 1 },
                "tool": { "value": "test.item.rod" }, "consumable": { "value": "test.item.bait" },
                "success_chance": { "value": 1 }
              }
            },
            {
              "id": "test.activity.trap", "category": "activity", "era": "test.era.base",
              "parameters": {
                "action": { "value": "pieger" }, "resource": { "value": "test.item.prey" }, "quantity": { "value": 1 },
                "tool": { "value": "test.item.trap" }, "consumable": { "value": "test.item.bait" },
                "success_chance": { "value": 1 }
              }
            },
            {
              "id": "test.activity.butcher", "category": "activity", "era": "test.era.base",
              "parameters": {
                "action": { "value": "depecer" }, "resource": { "value": "test.item.fallen_prey" }, "quantity": { "value": 1 },
                "output": { "value": "test.item.meat" }, "output_quantity": { "value": 2 },
                "byproduct": { "value": "test.item.hide" }, "byproduct_quantity": { "value": 1 }
              }
            },
            {
              "id": "test.activity.sort_state", "category": "activity", "era": "test.era.base",
              "parameters": { "action": { "value": "trier_par_etat" } }
            },
            {
              "id": "test.activity.ranger", "category": "activity", "era": "test.era.base",
              "parameters": { "action": { "value": "ranger" }, "resource": { "value": "test.item.wood" }, "quantity": { "value": 1 } }
            },
            {
              "id": "test.activity.ranger_all", "category": "activity", "era": "test.era.base",
              "parameters": { "action": { "value": "ranger" } }
            }
          ]
        }
        """;

    [Fact]
    public void AllSevenNewVerbs_AreAcceptedByTheContentContract()
    {
        var catalog = Catalog();
        var expected = new Dictionary<string, ContentActivityAction>
        {
            ["test.activity.extract"] = ContentActivityAction.Extract,
            ["test.activity.hunt"] = ContentActivityAction.Hunt,
            ["test.activity.fish"] = ContentActivityAction.Fish,
            ["test.activity.trap"] = ContentActivityAction.Trap,
            ["test.activity.butcher"] = ContentActivityAction.Butcher,
            ["test.activity.sort_state"] = ContentActivityAction.SortByState,
            ["test.activity.ranger"] = ContentActivityAction.Store
        };

        foreach (var pair in expected)
        {
            var entry = catalog.Get(ContentId.Parse(pair.Key));
            Assert.True(entry.IsSuccess, entry.Error?.Message);
            var parsed = ContentActivityDefinition.FromEntry(entry.Value, catalog.Version, catalog);
            Assert.True(parsed.IsSuccess, parsed.Error?.Message);
            Assert.Equal(pair.Value, parsed.Value.Action);
        }
    }

    [Fact]
    public void Ranger_RequiresResourceAndQuantityTogether()
    {
        var catalog = Catalog();
        var entry = new ContentEntry(
            ContentId.Parse("test.activity.bad_ranger"), ContentCategory.Activity,
            ContentId.Parse("test.era.base"),
            ImmutableDictionary<string, ContentParameter>.Empty
                .Add("action", Text("ranger"))
                .Add("resource", Text("test.item.wood")),
            ImmutableArray<ContentId>.Empty);

        var parsed = ContentActivityDefinition.FromEntry(entry, catalog.Version, catalog);

        Assert.True(parsed.IsFailure);
        Assert.Equal("content.invalid_parameter", parsed.Error?.Code);
    }

    [Fact]
    public void GenericCollector_CanHarvestWithoutCreatingOneJobPerResource()
    {
        var world = CreateWorld();
        Assign(world, "test.activity.assign_collector");
        var fruit = Node(world.Store, "test.item.fruit", 2, new WorldPosition(11, 10));
        var wood = Node(world.Store, "test.item.wood", 2, new WorldPosition(12, 10));
        var first = ContentActivityExecutor.Execute(world.Store, world.Catalog, Context(
            world, "test.activity.harvest", world.Actor, fruit, 10));
        var second = ContentActivityExecutor.Execute(world.Store, world.Catalog, Context(
            world, "test.activity.harvest_wood", world.Actor, wood, 11));

        Assert.Equal(ActivityResultStatus.Completed, first.Status);
        Assert.Equal(ActivityResultStatus.Completed, second.Status);
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.fruit"));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.wood"));
    }

    [Fact]
    public void Extract_TransformsTheBoneAndKeepsItsLocation()
    {
        var world = CreateWorld();
        var bone = Node(world.Store, "test.item.bone", 1, new WorldPosition(11, 10));

        var result = Execute(world, "test.activity.extract", world.Actor, bone, 10);

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.fat"));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.marrow"));
        Assert.Equal("test.item.treated_bone",
            world.Store.Get<ResourceNode>(bone).Value.Item.Value);
        Assert.Equal(new WorldPosition(11, 10),
            world.Store.Get<Location>(bone).Value.Position);
    }

    [Fact]
    public void Hunt_SuccessConsumesBaitAndLeavesAFallenPrey()
    {
        var world = CreateWorld();
        Stock(world, "test.item.spear", 1);
        Stock(world, "test.item.bait", 2);
        var prey = Node(world.Store, "test.item.prey", 1, new WorldPosition(11, 10));

        var result = Execute(world, "test.activity.hunt", world.Actor, prey, 10);

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Equal("test.item.fallen_prey",
            world.Store.Get<ResourceNode>(prey).Value.Item.Value);
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.bait"));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.spear"));
        AssertRisk(result, true);
    }

    [Fact]
    public void Hunt_FailureIsCompletedButDoesNotChangeThePrey()
    {
        var world = CreateWorld();
        Stock(world, "test.item.spear", 1);
        Stock(world, "test.item.bait", 2);
        var prey = Node(world.Store, "test.item.prey", 1, new WorldPosition(11, 10));

        var result = Execute(world, "test.activity.hunt_fail", world.Actor, prey, 10);

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Equal("test.item.prey",
            world.Store.Get<ResourceNode>(prey).Value.Item.Value);
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.bait"));
        AssertRisk(result, false);
    }

    [Fact]
    public void FishAndTrap_TransferExactlyOneUnitOnSuccess()
    {
        var world = CreateWorld();
        Stock(world, "test.item.rod", 1);
        Stock(world, "test.item.trap", 1);
        Stock(world, "test.item.bait", 3);
        var fish = Node(world.Store, "test.item.fish", 2, new WorldPosition(11, 10));
        var prey = Node(world.Store, "test.item.prey", 2, new WorldPosition(12, 10));

        var fished = Execute(world, "test.activity.fish", world.Actor, fish, 10);
        var trapped = Execute(world, "test.activity.trap", world.Actor, prey, 11);

        Assert.Equal(ActivityResultStatus.Completed, fished.Status);
        Assert.Equal(ActivityResultStatus.Completed, trapped.Status);
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.fish"));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.prey"));
        Assert.Equal(1, world.Store.Get<ResourceNode>(fish).Value.Quantity);
        Assert.Equal(1, world.Store.Get<ResourceNode>(prey).Value.Quantity);
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.bait"));
    }

    [Fact]
    public void Butcher_RemovesTheFallenPreyAndAddsBothOutputs()
    {
        var world = CreateWorld();
        var prey = Node(world.Store, "test.item.fallen_prey", 1, new WorldPosition(11, 10));

        var result = Execute(world, "test.activity.butcher", world.Actor, prey, 10);

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.False(world.Store.Contains(prey));
        Assert.Equal(2, Quantity(world.Store, world.Actor, "test.item.meat"));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.hide"));
    }

    [Fact]
    public void SortByState_GroupsUsableBeforeDegradedWithoutChangingQuantities()
    {
        var world = CreateWorld();
        Stock(world, "test.item.wood", 2);
        Stock(world, "test.item.degraded_meat", 3);
        Stock(world, "test.item.fruit", 4);

        var result = Execute(world, "test.activity.sort_state", world.Actor, null, 10);

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        var lines = world.Store.Get<Stock>(world.Actor).Value.Lines;
        Assert.Equal(
            new[] { "test.item.fruit", "test.item.wood", "test.item.degraded_meat" },
            lines.Select(line => line.Resource.Value).ToArray());
        Assert.Equal(new long[] { 4, 2, 3 }, lines.Select(line => line.Quantity).ToArray());
    }

    [Fact]
    public void Ranger_TransfersFromNodesAndPlainObjectsWithoutDuplication()
    {
        var world = CreateWorld();
        var node = Node(world.Store, "test.item.wood", 2, new WorldPosition(11, 10));
        var plain = world.Store.Create(ContentId.Parse("test.item.wood"), 1).Value;
        Assert.True(world.Store.Set(plain, new Location(new WorldPosition(12, 10))).IsSuccess);

        var fromNode = Execute(world, "test.activity.ranger", world.Actor, node, 10);
        var fromPlain = Execute(world, "test.activity.ranger", world.Actor, plain, 11);

        Assert.Equal(ActivityResultStatus.Completed, fromNode.Status);
        Assert.Equal(ActivityResultStatus.Completed, fromPlain.Status);
        Assert.Equal(2, Quantity(world.Store, world.Actor, "test.item.wood"));
        Assert.Equal(1, world.Store.Get<ResourceNode>(node).Value.Quantity);
        Assert.False(world.Store.Contains(plain));
    }

    [Fact]
    public void Ranger_WithoutAParameterPairTakesTheWholeNode()
    {
        var world = CreateWorld();
        var node = Node(world.Store, "test.item.wood", 3, new WorldPosition(11, 10));

        var result = Execute(world, "test.activity.ranger_all", world.Actor, node, 10);

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        Assert.Equal(3, Quantity(world.Store, world.Actor, "test.item.wood"));
        Assert.False(world.Store.Contains(node));
    }

    [Fact]
    public void Ranger_OutOfReachIsRefusedWithoutMutation()
    {
        var world = CreateWorld();
        var node = Node(world.Store, "test.item.wood", 2, new WorldPosition(30, 30));
        var before = Capture(world.Store);

        var result = Execute(world, "test.activity.ranger", world.Actor, node, 10);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("world.out_of_reach", result.Error?.Code);
        Assert.Equal(before, Capture(world.Store));
    }

    [Fact]
    public void RiskPreconditionFailure_DoesNotConsumeAnything()
    {
        var world = CreateWorld();
        var prey = Node(world.Store, "test.item.prey", 1, new WorldPosition(11, 10));
        var before = Capture(world.Store);

        var result = Execute(world, "test.activity.hunt", world.Actor, prey, 10);

        Assert.Equal(ActivityResultStatus.Refused, result.Status);
        Assert.Equal("activity.tool_required", result.Error?.Code);
        Assert.Equal(before, Capture(world.Store));
    }

    [Fact]
    public void NewVerbs_AreScheduledAndAppliedByTheDeferredRuntime()
    {
        var world = CreateWorld();
        Stock(world, "test.item.rod", 1);
        Stock(world, "test.item.spear", 1);
        Stock(world, "test.item.trap", 1);
        Stock(world, "test.item.bait", 4);
        var bone = Node(world.Store, "test.item.bone", 1, new WorldPosition(11, 10));
        var fish = Node(world.Store, "test.item.fish", 1, new WorldPosition(12, 10));
        var wood = Node(world.Store, "test.item.wood", 1, new WorldPosition(13, 10));
        var hunted = Node(world.Store, "test.item.prey", 1, new WorldPosition(11, 11));
        var trapped = Node(world.Store, "test.item.prey", 1, new WorldPosition(12, 11));
        var fallen = Node(world.Store, "test.item.fallen_prey", 1, new WorldPosition(13, 11));
        var runtime = new ActivityRuntime(world.Store, world.Catalog);

        var extracted = runtime.Schedule(Context(world, "test.activity.extract", world.Actor, bone, 10),
            SimulationDuration.Zero);
        var fished = runtime.Schedule(Context(world, "test.activity.fish", world.Actor, fish, 11),
            SimulationDuration.Zero);
        var stored = runtime.Schedule(Context(world, "test.activity.ranger", world.Actor, wood, 12),
            SimulationDuration.Zero);
        var sorted = runtime.Schedule(Context(world, "test.activity.sort_state", world.Actor, null, 13),
            SimulationDuration.Zero);
        var huntedResult = runtime.Schedule(Context(world, "test.activity.hunt", world.Actor, hunted, 14),
            SimulationDuration.Zero);
        var trappedResult = runtime.Schedule(Context(world, "test.activity.trap", world.Actor, trapped, 15),
            SimulationDuration.Zero);
        var butchered = runtime.Schedule(Context(world, "test.activity.butcher", world.Actor, fallen, 16),
            SimulationDuration.Zero);

        Assert.True(extracted.IsSuccess, extracted.Error?.Message);
        Assert.True(fished.IsSuccess, fished.Error?.Message);
        Assert.True(stored.IsSuccess, stored.Error?.Message);
        Assert.True(sorted.IsSuccess, sorted.Error?.Message);
        Assert.True(huntedResult.IsSuccess, huntedResult.Error?.Message);
        Assert.True(trappedResult.IsSuccess, trappedResult.Error?.Message);
        Assert.True(butchered.IsSuccess, butchered.Error?.Message);
        Assert.Equal(ActivityRuntime.ExtractEffectId, extracted.Value.EffectId);
        Assert.Equal(ActivityRuntime.FishEffectId, fished.Value.EffectId);
        Assert.Equal(ActivityRuntime.StoreEffectId, stored.Value.EffectId);
        Assert.Equal(ActivityRuntime.SortByStateEffectId, sorted.Value.EffectId);
        Assert.Equal(ActivityRuntime.HuntEffectId, huntedResult.Value.EffectId);
        Assert.Equal(ActivityRuntime.TrapEffectId, trappedResult.Value.EffectId);
        Assert.Equal(ActivityRuntime.ButcherEffectId, butchered.Value.EffectId);

        for (var tick = 10; tick <= 16; tick++)
            Assert.Equal(SystemExecutionStatus.Completed, runtime.Execute(Step(world.Session, tick)).Status);

        Assert.Equal(0, runtime.PendingCount);
        Assert.Equal("test.item.treated_bone", world.Store.Get<ResourceNode>(bone).Value.Item.Value);
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.fish"));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.wood"));
        Assert.Equal("test.item.fallen_prey", world.Store.Get<ResourceNode>(hunted).Value.Item.Value);
        Assert.False(world.Store.Contains(trapped));
        Assert.False(world.Store.Contains(fallen));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.prey"));
        Assert.Equal(2, Quantity(world.Store, world.Actor, "test.item.meat"));
        Assert.Equal(1, Quantity(world.Store, world.Actor, "test.item.hide"));
    }

    [Fact]
    public void RiskVerbs_ExecuteImmediateThroughTheRuntime()
    {
        var world = CreateWorld();
        Stock(world, "test.item.spear", 1);
        Stock(world, "test.item.bait", 1);
        var prey = Node(world.Store, "test.item.prey", 1, new WorldPosition(11, 10));
        var runtime = new ActivityRuntime(world.Store, world.Catalog);

        var result = runtime.ExecuteImmediate(Context(
            world, "test.activity.hunt", world.Actor, prey, 10));

        Assert.Equal(ActivityResultStatus.Completed, result.Status);
        AssertRisk(result, true);
        Assert.Equal("test.item.fallen_prey",
            world.Store.Get<ResourceNode>(prey).Value.Item.Value);
    }

    [Fact]
    public void RiskAttempt_ReplaysFromTheSameSeedAndSharesItsCorrelationId()
    {
        var world = CreateWorld();
        Stock(world, "test.item.spear", 1);
        Stock(world, "test.item.bait", 2);
        var prey = Node(world.Store, "test.item.prey", 1, new WorldPosition(11, 10));
        var context = Context(world, "test.activity.hunt_replay", world.Actor, prey, 10);
        var correlation = Guid.NewGuid();
        var before = new EntityStoreSystem(world.Store, SessionCodecs.Build()).CaptureState();
        Assert.NotNull(before);

        var first = ContentActivityExecutor.Execute(
            world.Store, world.Catalog, context, correlation, sessionSeed: 123456789);
        var restoredStore = new EntityStore();
        var restored = new EntityStoreSystem(restoredStore, SessionCodecs.Build());
        Assert.True(restored.RestoreState(before).IsSuccess, restored.ReadCapturedState(before).Error?.Message);
        var second = ContentActivityExecutor.Execute(
            restoredStore, world.Catalog, context, correlation, sessionSeed: 123456789);

        Assert.Equal(ActivityResultStatus.Completed, first.Status);
        Assert.Equal(ActivityResultStatus.Completed, second.Status);
        var firstRisk = Assert.IsType<ContentActivityRiskResolved>(
            first.Events.Single(item => item is ContentActivityRiskResolved));
        var secondRisk = Assert.IsType<ContentActivityRiskResolved>(
            second.Events.Single(item => item is ContentActivityRiskResolved));
        Assert.Equal(firstRisk.Success, secondRisk.Success);
        Assert.Equal(correlation, firstRisk.CorrelationId);
        Assert.Equal(correlation, secondRisk.CorrelationId);
        Assert.All(first.Events, item => Assert.Equal(correlation, item.CorrelationId));
        Assert.All(second.Events, item => Assert.Equal(correlation, item.CorrelationId));
        Assert.Equal(Capture(world.Store), Capture(restoredStore));
    }

    private static void AssertRisk(ActivityResult result, bool expected)
    {
        var risk = Assert.IsType<ContentActivityRiskResolved>(
            result.Events.Single(item => item is ContentActivityRiskResolved));
        Assert.Equal(expected, risk.Success);
        Assert.Contains(result.Events, item => item is ContentActivityExecuted);
    }

    private static ContentCatalog Catalog()
    {
        var loaded = ContentCatalog.Load(Document);
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var semantic = ContentSemanticValidator.Validate(loaded.Value);
        Assert.True(semantic.IsSuccess, semantic.Error?.Message);
        return loaded.Value;
    }

    private static ContentParameter Text(string value)
        => new(null, value, null, null);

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

    private static void Stock(World world, string item, long quantity = 1)
        => Stock(world.Store, world.Actor, item, quantity);

    private static void Stock(EntityStore store, EntityId actor, string item, long quantity = 1)
        => Assert.True(Stocks.Add(store, actor, ContentId.Parse(item), quantity).IsSuccess);

    private static long Quantity(EntityStore store, EntityId actor, string item)
        => Stocks.Quantity(store, actor, ContentId.Parse(item)).Value;

    private static void Assign(World world, string id)
    {
        var result = Execute(world, id, world.Actor, null, 1);
        Assert.Equal(ActivityResultStatus.Completed, result.Status);
    }

    private static ActivityContext Context(
        World world, ContentId id, EntityId actor, EntityId? target, long instant)
    {
        var entry = world.Catalog.Get(id);
        Assert.True(entry.IsSuccess, entry.Error?.Message);
        return new ActivityContext(
            new ActivityDefinition(entry.Value.Id,
                entry.Value.Metadata?.Version ?? world.Catalog.Version),
            world.Session, actor, new SimulationInstant(instant), target);
    }

    private static ActivityContext Context(
        World world, string id, EntityId actor, EntityId? target, long instant)
        => Context(world, ContentId.Parse(id), actor, target, instant);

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
