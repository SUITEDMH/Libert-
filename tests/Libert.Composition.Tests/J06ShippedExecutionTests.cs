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
using Xunit;

namespace Libert.Composition.Tests;

/// <summary>
/// Executes the shipped J06 fiches with valid targets and verifies their business
/// effects. A risky attempt may fail, but it must remain an explicit, correlated
/// completed attempt with exactly the declared consumable cost.
/// </summary>
public sealed class J06ShippedExecutionTests
{
    private static readonly string[] DirectExtractionIds =
    [
        "prehistoire.activity.j06_a01", "prehistoire.activity.j06_a02",
        "prehistoire.activity.j06_a03", "prehistoire.activity.j06_a05",
        "prehistoire.activity.j06_a07", "prehistoire.activity.j06_a08",
        "prehistoire.activity.j06_a09", "prehistoire.activity.j06_a10",
        "prehistoire.activity.j06_a11", "prehistoire.activity.j06_a12",
        "prehistoire.activity.j06_a13", "prehistoire.activity.j06_a14",
        "prehistoire.activity.j06_a15"
    ];

    [Fact]
    public void EveryShippedJ06Activity_ExecutesIndividually()
    {
        var catalog = LoadCatalog();
        var ids = ActivityIds(catalog);
        Assert.Equal(25, ids.Length);

        foreach (var id in ids)
        {
            var definition = Definition(catalog, id);
            var world = CreateWorld(catalog, definition);
            var result = Execute(world, catalog, definition.Definition.Id, world.Target);

            AssertCompleted(result, definition);
        }
    }

    [Fact]
    public void ExtractionAndTransformationEffects_AreExact()
    {
        var catalog = LoadCatalog();
        foreach (var id in DirectExtractionIds)
        {
            var definition = Definition(catalog, id);
            var world = CreateWorld(catalog, definition);
            var target = world.Target!.Value;
            var resource = definition.Resource!.Value;
            var nodeBefore = Harvesting.Remaining(world.Store, target);
            var stockBefore = Quantity(world.Store, world.Actor, resource);

            var result = Execute(world, catalog, id, target);

            AssertCompleted(result, definition);
            Assert.Equal(stockBefore + definition.Quantity,
                Quantity(world.Store, world.Actor, resource));
            Assert.Equal(nodeBefore - definition.Quantity,
                Harvesting.Remaining(world.Store, target));
        }

        var extract = Definition(catalog, "prehistoire.activity.j06_a04");
        var boneWorld = CreateWorld(catalog, extract);
        var bone = boneWorld.Target!.Value;
        var boneLocation = boneWorld.Store.Get<Location>(bone).Value.Position;
        var extracted = Execute(boneWorld, catalog, extract.Definition.Id, bone);
        AssertCompleted(extracted, extract);
        Assert.Equal(1, Quantity(boneWorld.Store, boneWorld.Actor,
            ContentId.Parse("prehistoire.item.graisse")));
        Assert.Equal(1, Quantity(boneWorld.Store, boneWorld.Actor,
            ContentId.Parse("prehistoire.item.moelle")));
        Assert.Equal(ContentId.Parse("prehistoire.item.os_traite"),
            boneWorld.Store.Get<ResourceNode>(bone).Value.Item);
        Assert.Equal(1, boneWorld.Store.Get<ResourceNode>(bone).Value.Quantity);
        Assert.Equal(boneLocation, boneWorld.Store.Get<Location>(bone).Value.Position);

        var butcher = Definition(catalog, "prehistoire.activity.j06_a18");
        var butcherWorld = CreateWorld(catalog, butcher);
        var fallenPrey = butcherWorld.Target!.Value;
        var butchered = Execute(butcherWorld, catalog, butcher.Definition.Id, fallenPrey);
        AssertCompleted(butchered, butcher);
        Assert.False(butcherWorld.Store.Contains(fallenPrey));
        Assert.Equal(2, Quantity(butcherWorld.Store, butcherWorld.Actor,
            ContentId.Parse("prehistoire.item.meat")));
        Assert.Equal(1, Quantity(butcherWorld.Store, butcherWorld.Actor,
            ContentId.Parse("prehistoire.item.peau")));
    }

    [Fact]
    public void RiskEffects_ConsumeBaitAndHonorTheResolvedOutcome()
    {
        var catalog = LoadCatalog();
        foreach (var id in new[]
                 {
                     "prehistoire.activity.j06_a06",
                     "prehistoire.activity.j06_a16",
                     "prehistoire.activity.j06_a17"
                 })
        {
            var definition = Definition(catalog, id);
            var world = CreateWorld(catalog, definition);
            var target = world.Target!.Value;
            var resource = definition.Resource!.Value;
            var bait = definition.Consumable!.Value;
            var tool = definition.Tool!.Value;
            var nodeBefore = Harvesting.Remaining(world.Store, target);
            var baitBefore = Quantity(world.Store, world.Actor, bait);
            var toolBefore = Quantity(world.Store, world.Actor, tool);
            var resourceBefore = Quantity(world.Store, world.Actor, resource);

            var result = Execute(world, catalog, id, target);

            AssertCompleted(result, definition);
            var risk = Assert.IsType<ContentActivityRiskResolved>(
                Assert.Single(result.Events.OfType<ContentActivityRiskResolved>()));
            Assert.Equal(baitBefore - 1, Quantity(world.Store, world.Actor, bait));
            Assert.Equal(toolBefore, Quantity(world.Store, world.Actor, tool));

            if (definition.Action == ContentActivityAction.Hunt)
            {
                if (risk.Success)
                {
                    Assert.Equal(ContentId.Parse("prehistoire.item.proie_abattue"),
                        world.Store.Get<ResourceNode>(target).Value.Item);
                    Assert.Equal(1, world.Store.Get<ResourceNode>(target).Value.Quantity);
                }
                else
                {
                    Assert.Equal(resource, world.Store.Get<ResourceNode>(target).Value.Item);
                    Assert.Equal(nodeBefore, Harvesting.Remaining(world.Store, target));
                }
                Assert.Equal(resourceBefore, Quantity(world.Store, world.Actor, resource));
            }
            else if (risk.Success)
            {
                Assert.Equal(resourceBefore + definition.Quantity,
                    Quantity(world.Store, world.Actor, resource));
                Assert.Equal(nodeBefore - definition.Quantity,
                    Harvesting.Remaining(world.Store, target));
            }
            else
            {
                Assert.Equal(resourceBefore, Quantity(world.Store, world.Actor, resource));
                Assert.Equal(nodeBefore, Harvesting.Remaining(world.Store, target));
            }
        }
    }

    [Fact]
    public void SortingAndRanger_PreserveEveryQuantity()
    {
        var catalog = LoadCatalog();
        foreach (var id in new[]
                 {
                     "prehistoire.activity.j06_a19",
                     "prehistoire.activity.j06_a20"
                 })
        {
            var definition = Definition(catalog, id);
            var world = CreateWorld(catalog, definition);
            Assert.True(world.Store.Set(world.Actor, Stock.Empty).IsSuccess);
            AddStock(world.Store, world.Actor, "prehistoire.item.viande_alteree", 3);
            AddStock(world.Store, world.Actor, "prehistoire.item.bois", 2);
            AddStock(world.Store, world.Actor, "prehistoire.item.proie_abattue", 1);
            AddStock(world.Store, world.Actor, "prehistoire.item.os_traite", 1);
            AddStock(world.Store, world.Actor, "prehistoire.item.fruit", 4);
            var before = StockQuantities(world.Store, world.Actor);

            var result = Execute(world, catalog, id, null);

            AssertCompleted(result, definition);
            var lines = world.Store.Get<Stock>(world.Actor).Value.Lines;
            var expected = id.EndsWith("a19", StringComparison.Ordinal)
                ? new[]
                {
                    "prehistoire.item.bois", "prehistoire.item.fruit",
                    "prehistoire.item.os_traite", "prehistoire.item.proie_abattue",
                    "prehistoire.item.viande_alteree"
                }
                : new[]
                {
                    "prehistoire.item.proie_abattue", "prehistoire.item.os_traite",
                    "prehistoire.item.bois", "prehistoire.item.fruit",
                    "prehistoire.item.viande_alteree"
                };
            Assert.Equal(expected, lines.Select(line => line.Resource.Value).ToArray());
            AssertQuantitiesEqual(before, StockQuantities(world.Store, world.Actor));
        }

        var ranger = Definition(catalog, "prehistoire.activity.j06_a21");
        var rangerWorld = CreateWorld(catalog, ranger);
        var node = rangerWorld.Target!.Value;
        var wood = ContentId.Parse("prehistoire.item.bois");
        var total = Quantity(rangerWorld.Store, rangerWorld.Actor, wood)
            + Harvesting.Remaining(rangerWorld.Store, node);
        var otherBefore = StockQuantities(rangerWorld.Store, rangerWorld.Actor);

        var stored = Execute(rangerWorld, catalog, ranger.Definition.Id, node);

        AssertCompleted(stored, ranger);
        Assert.False(rangerWorld.Store.Contains(node));
        Assert.Equal(total, Quantity(rangerWorld.Store, rangerWorld.Actor, wood));
        var otherAfter = StockQuantities(rangerWorld.Store, rangerWorld.Actor);
        foreach (var pair in otherBefore.Where(pair => pair.Key != wood))
            Assert.Equal(pair.Value, otherAfter[pair.Key]);
    }

    [Fact]
    public void PhysicalTransport_RequiresTheDestinationAndPreservesQuantity()
    {
        var catalog = LoadCatalog();
        foreach (var id in new[]
                 {
                     "prehistoire.activity.j06_a22",
                     "prehistoire.activity.j06_a23",
                     "prehistoire.activity.j06_a24"
                 })
        {
            var definition = Definition(catalog, id);
            var world = CreateWorld(catalog, definition);
            var target = world.Target!.Value;
            var quantityBefore = Harvesting.Remaining(world.Store, target);

            var picked = Execute(world, catalog, id, target);
            AssertCompleted(picked, definition);
            Assert.Equal(world.Actor, world.Store.Get<CarriedBy>(target).Value.Carrier);
            Assert.Equal(quantityBefore, Harvesting.Remaining(world.Store, target));

            Assert.True(world.Store.Set(world.Actor,
                new Location(new WorldPosition(30, 30))).IsSuccess);
            var outsideBefore = Capture(world.Store);
            var outside = Execute(world, catalog, id, target);
            Assert.Equal(ActivityResultStatus.Refused, outside.Status);
            Assert.Equal("world.destination_required", outside.Error?.Code);
            Assert.Equal(outsideBefore, Capture(world.Store));

            Assert.True(world.Store.Set(world.Actor,
                new Location(new WorldPosition(2, 2))).IsSuccess);
            var dropped = Execute(world, catalog, id, target);
            AssertCompleted(dropped, definition);
            Assert.True(world.Store.Get<CarriedBy>(target).IsFailure);
            Assert.Equal(new WorldPosition(2, 2),
                world.Store.Get<Location>(target).Value.Position);
            Assert.Equal(quantityBefore, Harvesting.Remaining(world.Store, target));
        }
    }

    [Fact]
    public void StockDelivery_MovesEveryUnitToTheCampWithoutLoss()
    {
        var catalog = LoadCatalog();
        var definition = Definition(catalog, "prehistoire.activity.j06_a25");
        var world = CreateWorld(catalog, definition);
        var camp = world.Target!.Value;
        var wood = ContentId.Parse("prehistoire.item.bois");
        Assert.True(Stocks.Add(world.Store, camp, wood, 5).IsSuccess);
        var actorBefore = StockQuantities(world.Store, world.Actor);
        var campBefore = StockQuantities(world.Store, camp);

        var delivered = Execute(world, catalog, definition.Definition.Id, camp);

        AssertCompleted(delivered, definition);
        Assert.Empty(world.Store.Get<Stock>(world.Actor).Value.Lines);
        var actorAfter = StockQuantities(world.Store, world.Actor);
        var campAfter = StockQuantities(world.Store, camp);
        foreach (var pair in actorBefore)
        {
            var campQuantity = campBefore.GetValueOrDefault(pair.Key)
                + pair.Value;
            Assert.Equal(campQuantity, campAfter[pair.Key]);
            Assert.Equal(0, actorAfter.GetValueOrDefault(pair.Key));
        }
    }

    [Fact]
    public void WrongTargetsReachAndMissingPrerequisites_AreAtomicRefusals()
    {
        var catalog = LoadCatalog();
        foreach (var id in ActivityIds(catalog).Take(18))
        {
            var definition = Definition(catalog, id);
            var world = CreateWorld(catalog, definition);
            var wrong = Node(world.Store, ContentId.Parse("prehistoire.item.viande_alteree"),
                5, 5, new WorldPosition(11, 10));
            var before = Capture(world.Store);

            var result = Execute(world, catalog, id, wrong);

            Assert.Equal(ActivityResultStatus.Refused, result.Status);
            Assert.Equal("activity.resource_mismatch", result.Error?.Code);
            Assert.Equal(before, Capture(world.Store));
        }

        var harvest = Definition(catalog, "prehistoire.activity.j06_a01");
        var harvestWorld = CreateWorld(catalog, harvest);
        var node = harvestWorld.Target!.Value;
        Assert.True(harvestWorld.Store.Set(node,
            new Location(new WorldPosition(30, 30))).IsSuccess);
        var reachBefore = Capture(harvestWorld.Store);
        var outOfReach = Execute(harvestWorld, catalog, harvest.Definition.Id, node);
        Assert.Equal(ActivityResultStatus.Refused, outOfReach.Status);
        Assert.Equal("world.out_of_reach", outOfReach.Error?.Code);
        Assert.Equal(reachBefore, Capture(harvestWorld.Store));

        var hunt = Definition(catalog, "prehistoire.activity.j06_a06");
        var huntWorld = CreateWorld(catalog, hunt);
        Assert.True(Stocks.Remove(huntWorld.Store, huntWorld.Actor,
            ContentId.Parse("prehistoire.item.appat"), 10).IsSuccess);
        var prerequisiteBefore = Capture(huntWorld.Store);
        var missingBait = Execute(huntWorld, catalog, hunt.Definition.Id, huntWorld.Target);
        Assert.Equal(ActivityResultStatus.Refused, missingBait.Status);
        Assert.Equal("activity.consumable_required", missingBait.Error?.Code);
        Assert.Equal(prerequisiteBefore, Capture(huntWorld.Store));

        foreach (var id in new[]
                 {
                     "prehistoire.activity.j06_a19",
                     "prehistoire.activity.j06_a20"
                 })
        {
            var definition = Definition(catalog, id);
            var world = CreateWorld(catalog, definition);
            var target = Node(world.Store, ContentId.Parse("prehistoire.item.bois"),
                2, 4, new WorldPosition(11, 10));
            var before = Capture(world.Store);
            var result = Execute(world, catalog, id, target);
            Assert.Equal(ActivityResultStatus.Refused, result.Status);
            Assert.Equal("activity.target_forbidden", result.Error?.Code);
            Assert.Equal(before, Capture(world.Store));
        }
    }

    [Fact]
    public void StockDelivery_RefusesOutsideAnEmptyStockWithoutMutation()
    {
        var catalog = LoadCatalog();
        var definition = Definition(catalog, "prehistoire.activity.j06_a25");
        var outsideWorld = CreateWorld(catalog, definition);
        Assert.True(outsideWorld.Store.Set(outsideWorld.Actor,
            new Location(new WorldPosition(10, 10))).IsSuccess);
        var outsideBefore = Capture(outsideWorld.Store);
        var outside = Execute(outsideWorld, catalog, definition.Definition.Id, outsideWorld.Target);
        Assert.Equal(ActivityResultStatus.Refused, outside.Status);
        Assert.Equal("world.destination_required", outside.Error?.Code);
        Assert.Equal(outsideBefore, Capture(outsideWorld.Store));

        var emptyWorld = CreateWorld(catalog, definition);
        Assert.True(emptyWorld.Store.Set(emptyWorld.Actor, Stock.Empty).IsSuccess);
        var emptyBefore = Capture(emptyWorld.Store);
        var empty = Execute(emptyWorld, catalog, definition.Definition.Id, emptyWorld.Target);
        Assert.Equal(ActivityResultStatus.Refused, empty.Status);
        Assert.Equal("activity.stock_empty", empty.Error?.Code);
        Assert.Equal(emptyBefore, Capture(emptyWorld.Store));
    }

    private static void AssertCompleted(
        ActivityResult result,
        ContentActivityDefinition definition)
    {
        Assert.True(result.Status == ActivityResultStatus.Completed,
            $"{definition.Definition.Id}: {result.Status} {result.Error?.Code} {result.Error?.Message}");
        var executed = Assert.IsType<ContentActivityExecuted>(
            Assert.Single(result.Events.OfType<ContentActivityExecuted>()));
        Assert.Equal(definition.Definition.Id, executed.Definition);
        Assert.Equal(definition.Action, executed.Action);
        Assert.NotEqual(Guid.Empty, executed.CorrelationId);
        Assert.All(result.Events, item => Assert.Equal(executed.CorrelationId, item.CorrelationId));
        if (definition.Action is ContentActivityAction.Hunt
            or ContentActivityAction.Fish or ContentActivityAction.Trap)
        {
            Assert.Single(result.Events.OfType<ContentActivityRiskResolved>());
        }
    }

    private static TestWorld CreateWorld(
        ContentCatalog catalog,
        ContentActivityDefinition definition)
    {
        var store = new EntityStore();
        var session = SessionId.New();
        var actor = CharacterFactory.Create(
            store, "J06 test", new SimulationInstant(0)).Value;
        Assert.True(store.Set(actor, new Location(new WorldPosition(10, 10))).IsSuccess);
        Assert.True(Jobs.Assign(store, actor,
            ContentId.Parse("prehistoire.job.collector"), new SimulationInstant(0)).IsSuccess);

        foreach (var item in new[]
                 {
                     "prehistoire.item.lance", "prehistoire.item.baton_peche",
                     "prehistoire.item.piege", "prehistoire.item.appat"
                 })
        {
            AddStock(store, actor, item, 10);
        }
        AddStock(store, actor, "prehistoire.item.bois", 2);
        AddStock(store, actor, "prehistoire.item.viande_alteree", 1);

        EntityId? target = null;
        EntityId? camp = null;
        if (definition.Action == ContentActivityAction.Transport
            && definition.Destination is not null)
        {
            var createdCamp = Zones.Create(store, "camp",
                new ZoneBounds(0, 0, 5, 5), terrain: TerrainKind.Camp);
            Assert.True(createdCamp.IsSuccess, createdCamp.Error?.Message);
            camp = createdCamp.Value;
        }

        if (definition.Action == ContentActivityAction.Transport)
        {
            if (definition.Mode == "deliver_stock")
            {
                Assert.True(camp is not null);
                Assert.True(store.Set(actor,
                    new Location(new WorldPosition(2, 2))).IsSuccess);
                target = camp;
            }
            else
            {
                var resource = definition.AcceptedResources.Length > 0
                    ? definition.AcceptedResources[0]
                    : definition.Resource ?? ContentId.Parse("prehistoire.item.bois");
                target = Node(store, resource, 2, 4, new WorldPosition(11, 10));
            }
        }
        else
        {
            var resource = definition.Resource ?? ContentId.Parse("prehistoire.item.bois");
            switch (definition.Action)
            {
                case ContentActivityAction.Sort:
                case ContentActivityAction.SortByState:
                case ContentActivityAction.AssignJob:
                case ContentActivityAction.AddStock:
                    break;
                case ContentActivityAction.Store:
                {
                    var quantity = definition.QuantityDeclared ? definition.Quantity : 2;
                    target = Node(store, resource, quantity, quantity + 2,
                        new WorldPosition(11, 10));
                    break;
                }
                case ContentActivityAction.Extract:
                case ContentActivityAction.Hunt:
                {
                    var capacity = Math.Max(1, definition.RemainderQuantity);
                    target = Node(store, resource, 1, capacity, new WorldPosition(11, 10));
                    break;
                }
                case ContentActivityAction.Fish:
                case ContentActivityAction.Trap:
                {
                    var quantity = Math.Max(1, definition.Quantity);
                    target = Node(store, resource, quantity, quantity + 2,
                        new WorldPosition(11, 10));
                    break;
                }
                case ContentActivityAction.Butcher:
                    target = Node(store, resource, 1, 1, new WorldPosition(11, 10));
                    break;
                case ContentActivityAction.Harvest:
                case ContentActivityAction.Dig:
                case ContentActivityAction.Fell:
                {
                    var quantity = Math.Max(2, definition.Quantity);
                    target = Node(store, resource, quantity, quantity + 2,
                        new WorldPosition(11, 10));
                    break;
                }
                default:
                    throw new InvalidOperationException(
                        $"No fixture for {definition.Action} in {definition.Definition.Id}.");
            }
        }

        return new TestWorld(store, session, actor, target);
    }

    private static EntityId Node(
        EntityStore store,
        ContentId resource,
        int quantity,
        int capacity,
        WorldPosition position)
    {
        var id = store.Create().Value;
        Assert.True(store.Add(id, new ResourceNode(resource, quantity, capacity)).IsSuccess);
        Assert.True(store.Set(id, new Location(position)).IsSuccess);
        return id;
    }

    private static ActivityResult Execute(
        TestWorld world,
        ContentCatalog catalog,
        string id,
        EntityId? target)
        => Execute(world, catalog, ContentId.Parse(id), target);

    private static ActivityResult Execute(
        TestWorld world,
        ContentCatalog catalog,
        ContentId id,
        EntityId? target)
    {
        var entry = catalog.Get(id);
        Assert.True(entry.IsSuccess, entry.Error?.Message);
        var context = new ActivityContext(
            new ActivityDefinition(id, entry.Value.Metadata?.Version ?? catalog.Version),
            world.Session, world.Actor, new SimulationInstant(10), target);
        return ContentActivityExecutor.Execute(world.Store, catalog, context);
    }

    private static ContentActivityDefinition Definition(ContentCatalog catalog, string id)
    {
        var entry = catalog.Get(ContentId.Parse(id));
        Assert.True(entry.IsSuccess, entry.Error?.Message);
        var parsed = ContentActivityDefinition.FromEntry(entry.Value, catalog.Version, catalog);
        Assert.True(parsed.IsSuccess, $"{id}: {parsed.Error?.Message}");
        return parsed.Value;
    }

    private static string[] ActivityIds(ContentCatalog catalog)
        => catalog.Entries
            .Where(entry => entry.Id.Value.StartsWith(
                "prehistoire.activity.j06_a", StringComparison.Ordinal))
            .Select(entry => entry.Id.Value)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

    private static ContentCatalog LoadCatalog()
    {
        var loaded = ContentCatalog.Load(File.ReadAllText(RepoFile(
            "godot/content/prehistoire.json")));
        Assert.True(loaded.IsSuccess, loaded.Error?.Message);
        var semantic = ContentSemanticValidator.Validate(loaded.Value);
        Assert.True(semantic.IsSuccess, semantic.Error?.Message);
        return loaded.Value;
    }

    private static long Quantity(EntityStore store, EntityId holder, ContentId resource)
        => Stocks.Quantity(store, holder, resource).Value;

    private static void AddStock(EntityStore store, EntityId actor, string item, long quantity)
        => Assert.True(Stocks.Add(store, actor, ContentId.Parse(item), quantity).IsSuccess);

    private static Dictionary<ContentId, long> StockQuantities(EntityStore store, EntityId holder)
    {
        var result = new Dictionary<ContentId, long>();
        var stock = store.Get<Stock>(holder);
        if (stock.IsFailure)
            return result;
        foreach (var line in stock.Value.Lines)
            result.Add(line.Resource, line.Quantity);
        return result;
    }

    private static void AssertQuantitiesEqual(
        Dictionary<ContentId, long> expected,
        Dictionary<ContentId, long> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var pair in expected)
            Assert.Equal(pair.Value, actual[pair.Key]);
    }

    private static string Capture(EntityStore store)
        => new EntityStoreSystem(store, SessionCodecs.Build()).CaptureState() ?? "empty";

    private static string RepoFile(string relative)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relative);
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent!;
        }
        throw new InvalidOperationException($"Fichier introuvable : {relative}");
    }

    private sealed record TestWorld(
        EntityStore Store,
        SessionId Session,
        EntityId Actor,
        EntityId? Target);
}
