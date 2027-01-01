using System.Text.Json.Nodes;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class WorldRegionRestoreTests
{
    [Fact]
    public void RestoreRegion_IntoExistingStore_KeepsUnrelatedEntitiesAndRestoresClosure()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var root = Zone(source, Guid.NewGuid(), "root", new ZoneBounds(0, 0, 100, 100));
        var child = Zone(source, Guid.NewGuid(), "child", new ZoneBounds(10, 10, 20, 20), root);
        var outsideZone = Zone(source, Guid.NewGuid(), "outside", new ZoneBounds(200, 200, 210, 210));
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 100, 100), [child]);
        var simulation = new RegionSimulationState(new SimulationInstant(77), 11);
        Assert.True(source.Set(region, source.Get<WorldRegion>(region).Value with { Simulation = simulation }).IsSuccess);
        var inside = Entity(source, Guid.NewGuid(), new Location(new WorldPosition(15, 15)));
        var outside = Entity(source, Guid.NewGuid(), new Location(new WorldPosition(200, 200)));
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);

        var target = new EntityStore();
        var unrelated = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(300, 300)));
        // The parent zone is already present and identical: it is reused, not cloned.
        Assert.True(target.AddEntity(root).IsSuccess);
        Assert.True(target.Add(root, source.Get<Zone>(root).Value).IsSuccess);
        Assert.True(target.AddEntity(region).IsSuccess);
        Assert.True(target.Add(region, source.Get<WorldRegion>(region).Value).IsSuccess);
        var targetSystem = new EntityStoreSystem(target, codecs);
        var beforeUnrelated = target.Get<Location>(unrelated).Value;

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.Equal(5, target.Count);
        Assert.True(target.Contains(region));
        Assert.True(target.Contains(child));
        Assert.True(target.Contains(inside));
        Assert.False(target.Contains(outsideZone));
        Assert.False(target.Contains(outside));
        Assert.True(target.Contains(unrelated));
        Assert.Equal(beforeUnrelated, target.Get<Location>(unrelated).Value);
        Assert.Equal(simulation, target.Get<WorldRegion>(region).Value.Simulation);
        Assert.Equal([child], target.Get<WorldRegion>(region).Value.Zones.ToArray());
        Assert.Equal(root, target.Get<Zone>(child).Value.Parent);
        Assert.Equal(1, target.With<Zone>().Count(id => id == root));
    }

    [Fact]
    public void RestoreRegion_WithMissingDecodedEntityList_ReturnsFailureWithoutMutation()
    {
        var codecs = SessionCodecs.Build();
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(),
            new Location(new WorldPosition(50, 50)));
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();

        var restored = WorldRegionRestore.RestoreRegion(
            targetSystem, new CapturedEntityStoreState(null!), EntityId.New());

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_ConflictingExistingEntity_RefusesWithoutChangingTheStore()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var zone = Zone(source, Guid.NewGuid(), "zone", new ZoneBounds(0, 0, 10, 10));
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 10, 10), [zone]);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);

        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(50, 50)));
        Assert.True(target.AddEntity(region).IsSuccess);
        Assert.True(target.Add(region, new WorldRegion("different", new ZoneBounds(0, 0, 10, 10))
        {
            Zones = [zone]
        }).IsSuccess);
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_duplicate_id", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
        Assert.False(target.Contains(zone));
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_IncludesParentRegionAndCarrierDependencies()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var root = Zone(source, Guid.NewGuid(), "root", new ZoneBounds(0, 0, 100, 100));
        var child = Zone(source, Guid.NewGuid(), "child", new ZoneBounds(10, 10, 20, 20), root);
        var parentRegion = Region(source, Guid.NewGuid(), "parent",
            new ZoneBounds(0, 0, 100, 100), [root]);
        var region = Region(source, Guid.NewGuid(), "child region",
            new ZoneBounds(10, 10, 20, 20), [child], parentRegion);
        var carrier = Entity(source, Guid.NewGuid(), new Location(new WorldPosition(200, 200)));
        var item = Entity(source, Guid.NewGuid(),
            new Location(new WorldPosition(15, 15)), new CarriedBy(carrier));
        var outside = Entity(source, Guid.NewGuid(), new Location(new WorldPosition(200, 200)));
        var outsideChildRegion = Entity(source, Guid.NewGuid(),
            new Location(new WorldPosition(50, 50)));
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var target = new EntityStore();
        var targetSystem = new EntityStoreSystem(target, codecs);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.True(target.Contains(parentRegion));
        Assert.True(target.Contains(root));
        Assert.True(target.Contains(child));
        Assert.True(target.Contains(region));
        Assert.True(target.Contains(carrier));
        Assert.True(target.Contains(item));
        Assert.False(target.Contains(outside));
        Assert.False(target.Contains(outsideChildRegion));
        Assert.Equal(6, target.Count);
    }

    [Fact]
    public void RestoreRegion_InvalidGeometry_RefusesBeforeCreatingAnything()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var zone = Zone(source, Guid.NewGuid(), "zone", new ZoneBounds(10, 10, 20, 20));
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 5, 5), [zone]);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(50, 50)));
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsFailure);
        Assert.Equal("world.region_zone_outside", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
        Assert.False(target.Contains(zone));
        Assert.False(target.Contains(region));
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_MissingZoneReference_IsRefusedWithoutMutation()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var missing = EntityId.New();
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 10, 10), [missing]);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var target = new EntityStore();
        var targetSystem = new EntityStoreSystem(target, codecs);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsFailure);
        Assert.Equal("world.restore_missing_reference", restored.Error?.Code);
        Assert.Equal(0, target.Count);
    }

    [Fact]
    public void RestoreRegion_WithAnEmptyDecodedCarrierReference_IsRefusedWithoutMutation()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var zone = Zone(source, Guid.NewGuid(), "zone", new ZoneBounds(0, 0, 10, 10));
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 10, 10), [zone]);
        _ = Entity(source, Guid.NewGuid(),
            new Location(new WorldPosition(5, 5)),
            new CarriedBy(new EntityId(Guid.Empty)));
        var sourceSystem = new EntityStoreSystem(source, codecs);
        var capture = sourceSystem.CaptureDecodedState();
        Assert.True(capture.IsSuccess, capture.Error?.Message);
        var target = new EntityStore();
        _ = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(50, 50)));
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture.Value, region);

        Assert.True(restored.IsFailure);
        Assert.Equal("world.restore_invalid_reference", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
    }

    [Fact]
    public void RestoreRegion_FromJson_RefusesUnknownComponentsOutsideTheClosure()
    {
        var state = RegionCaptureWithComponent(
            onRegion: false, "test.missing", out var region, out var outside);
        var codecs = SessionCodecs.Build();
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(300, 300)));
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();

        var complete = targetSystem.ReadCapturedState(state);
        Assert.True(complete.IsFailure);
        Assert.Equal("entity.restore_unknown_component", complete.Error?.Code);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, state, region);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_unknown_component", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
        Assert.False(target.Contains(region));
        Assert.False(target.Contains(outside));
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_FromJson_SkipsInvalidValuesOutsideTheClosure()
    {
        var state = RegionCaptureWithComponent(
            onRegion: false, "ai.needs", out var region, out var outside);
        var codecs = SessionCodecs.Build();
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(300, 300)));
        var targetSystem = new EntityStoreSystem(target, codecs);

        var complete = targetSystem.ReadCapturedState(state);
        Assert.True(complete.IsFailure);
        Assert.Equal("ai.needs_invalid", complete.Error?.Code);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, state, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.True(target.Contains(region));
        Assert.False(target.Contains(outside));
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_FromJson_SkipsInvalidInheritancePlanOutsideTheClosure()
    {
        var state = RegionCaptureWithComponent(
            onRegion: false, "character.inheritance_plan", out var region, out var outside);
        var codecs = SessionCodecs.Build();
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(300, 300)));
        var targetSystem = new EntityStoreSystem(target, codecs);

        var complete = targetSystem.ReadCapturedState(state);
        Assert.True(complete.IsFailure);
        Assert.Equal("inheritance.plan_invalid", complete.Error?.Code);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, state, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.True(target.Contains(region));
        Assert.False(target.Contains(outside));
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_FromJson_RefusesInvalidInheritancePlanInsideTheClosure()
    {
        var state = RegionCaptureWithComponent(
            onRegion: true, "character.inheritance_plan", out var region, out _);
        var codecs = SessionCodecs.Build();
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(300, 300)));
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, state, region);

        Assert.True(restored.IsFailure);
        Assert.Equal("inheritance.plan_invalid", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
        Assert.False(target.Contains(region));
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_FromJson_RefusesUnknownComponentsInsideTheClosure()
    {
        var state = RegionCaptureWithComponent(
            onRegion: true, "test.missing", out var region, out _);
        var codecs = SessionCodecs.Build();
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(300, 300)));
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, state, region);

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_unknown_component", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
        Assert.False(target.Contains(region));
        Assert.True(target.Contains(sentinel));
    }

    [Fact]
    public void RestoreRegion_FromJson_ReusesAnIdenticalTargetDependency()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var root = Zone(source, Guid.NewGuid(), "root", new ZoneBounds(0, 0, 100, 100));
        var region = Region(source, Guid.NewGuid(), "base",
            new ZoneBounds(0, 0, 100, 100), [root]);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var target = new EntityStore();
        Assert.True(target.AddEntity(root).IsSuccess);
        Assert.True(target.Add(root, source.Get<Zone>(root).Value).IsSuccess);
        var sentinel = Entity(target, Guid.NewGuid(), new Location(new WorldPosition(300, 300)));
        var targetSystem = new EntityStoreSystem(target, codecs);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.True(target.Contains(region));
        Assert.Equal(3, target.Count);
        Assert.True(target.Contains(sentinel));
        Assert.Equal(root, target.Get<WorldRegion>(region).Value.Zones.Single());
    }

    [Fact]
    public void RestoreRegion_FromJson_ClosesFamilySuccessionAllianceAndConflictReferences()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var zone = Zone(source, Guid.NewGuid(), "zone", new ZoneBounds(0, 0, 10, 10));
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 10, 10), [zone]);
        var family = Families.Create(source, "Dawn").Value;
        var ally = Families.Create(source, "Dusk").Value;
        var rival = Families.Create(source, "Ember").Value;
        var head = CharacterFactory.Create(source, "Head", SimulationInstant.Zero).Value;
        var heir = CharacterFactory.Create(source, "Heir", SimulationInstant.Zero).Value;
        Assert.True(source.Add(head, new Location(new WorldPosition(5, 5))).IsSuccess);
        Assert.True(source.Add(heir, new Location(new WorldPosition(200, 200))).IsSuccess);
        Assert.True(Families.Join(source, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(source, heir, family, FamilyRole.Member).IsSuccess);
        Assert.True(Succession.Designate(source, family, heir, SimulationInstant.Zero).IsSuccess);
        Assert.True(Alliances.Form(source, family, ally, SimulationInstant.Zero).IsSuccess);
        Assert.True(Conflicts.Declare(source, family, rival, SimulationInstant.Zero).IsSuccess);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var target = new EntityStore();
        var targetSystem = new EntityStoreSystem(target, codecs);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.True(target.Contains(family));
        Assert.True(target.Contains(head));
        Assert.True(target.Contains(heir));
        Assert.True(target.Contains(ally));
        Assert.True(target.Contains(rival));
        Assert.Equal(heir, Succession.Designation(target, family).Value!.Heir);
        Assert.True(Alliances.AreAllied(target, family, ally).Value);
        Assert.True(Conflicts.AreInConflict(target, family, rival).Value);
    }

    [Fact]
    public void RestoreRegion_FromJson_ClosesInheritancePlanReferences()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var zone = Zone(source, Guid.NewGuid(), "zone", new ZoneBounds(0, 0, 10, 10));
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 10, 10), [zone]);
        var owner = CharacterFactory.Create(source, "Owner", SimulationInstant.Zero).Value;
        var recipient = CharacterFactory.Create(source, "Recipient", SimulationInstant.Zero).Value;
        Assert.True(source.Add(owner, new Location(new WorldPosition(5, 5))).IsSuccess);
        Assert.True(source.Add(recipient, new Location(new WorldPosition(200, 200))).IsSuccess);
        Assert.True(InheritancePlans.SetEqual(source, owner, [recipient],
            SimulationInstant.Zero).IsSuccess);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var target = new EntityStore();
        var targetSystem = new EntityStoreSystem(target, codecs);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.True(target.Contains(owner));
        Assert.True(target.Contains(recipient),
            "A testament must retain every selected beneficiary in the closure.");
        Assert.Equal(recipient, InheritancePlans.Get(target, owner).Value!
            .Beneficiaries[0].Recipient);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RestoreRegion_FromJson_ClosesIncomingSymmetricFamilyLinks(bool alliance)
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var zone = Zone(source, Guid.NewGuid(), "zone", new ZoneBounds(0, 0, 10, 10));
        var region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 10, 10), [zone]);
        var family = Families.Create(source, "Dawn").Value;
        var other = Families.Create(source, "Dusk").Value;
        Assert.True(source.Add(other, new Location(new WorldPosition(200, 200))).IsSuccess);
        var member = CharacterFactory.Create(source, "Member", SimulationInstant.Zero).Value;
        Assert.True(source.Add(member, new Location(new WorldPosition(5, 5))).IsSuccess);
        Assert.True(Families.Join(source, member, family, FamilyRole.Member).IsSuccess);
        if (alliance)
            Assert.True(Alliances.Form(source, other, family, SimulationInstant.Zero).IsSuccess);
        else
            Assert.True(Conflicts.Declare(source, other, family, SimulationInstant.Zero).IsSuccess);
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var target = new EntityStore();
        var targetSystem = new EntityStoreSystem(target, codecs);

        var restored = WorldRegionRestore.RestoreRegion(targetSystem, capture, region);

        Assert.True(restored.IsSuccess, restored.Error?.Message);
        Assert.True(target.Contains(other),
            "An incoming symmetric family link must retain its other family.");
        if (alliance)
        {
            Assert.True(Alliances.AreAllied(target, family, other).Value);
            Assert.Equal("alliance.exists",
                Alliances.Form(target, family, other, SimulationInstant.Zero).Error?.Code);
        }
        else
        {
            Assert.True(Conflicts.AreInConflict(target, family, other).Value);
            Assert.Equal("conflict.exists",
                Conflicts.Declare(target, family, other, SimulationInstant.Zero).Error?.Code);
        }
    }

    [Fact]
    public void RestoreRegion_WithThrowingCodecMetadata_ReturnsFailureWithoutMutation()
    {
        var codecs = SessionCodecs.Build();
        var target = new EntityStore();
        var sentinel = Entity(target, Guid.NewGuid(),
            new Location(new WorldPosition(50, 50)));
        var targetSystem = new EntityStoreSystem(target, codecs);
        var before = targetSystem.CaptureState();
        var capture = new CapturedEntityStoreState([
            new CapturedEntityState(new EntityInfo(EntityId.New(), null, 0), [
                new CapturedComponentState(new ThrowingMetadataCodec(),
                    new Location(new WorldPosition(5, 5)))
            ])
        ]);

        var restored = WorldRegionRestore.RestoreRegion(
            targetSystem, capture, EntityId.New());

        Assert.True(restored.IsFailure);
        Assert.Equal("entity.restore_invalid_state", restored.Error?.Code);
        Assert.Equal(before, targetSystem.CaptureState());
        Assert.True(target.Contains(sentinel));
    }

    private static string RegionCaptureWithComponent(
        bool onRegion,
        string key,
        out EntityId region,
        out EntityId outside)
    {
        var source = new EntityStore();
        var codecs = SessionCodecs.Build();
        var zone = Zone(source, Guid.NewGuid(), "zone", new ZoneBounds(0, 0, 10, 10));
        region = Region(source, Guid.NewGuid(), "base", new ZoneBounds(0, 0, 10, 10), [zone]);
        outside = Entity(source, Guid.NewGuid(), new Location(new WorldPosition(200, 200)));
        var capture = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(capture);
        var root = JsonNode.Parse(capture)!.AsObject();
        AddComponent(root, onRegion ? region : outside, key);
        return root.ToJsonString();
    }

    private static void AddComponent(JsonObject root, EntityId id, string key)
    {
        var entity = root["entities"]!.AsArray()
            .Select(node => node!.AsObject())
            .Single(candidate => candidate["id"]!.GetValue<string>()
                == id.Value.ToString("D"));
        entity["components"]!.AsArray().Add(new JsonObject
        {
            ["key"] = key,
            ["value"] = new JsonObject()
        });
    }

    private sealed class ThrowingMetadataCodec : IComponentCodecEntry
    {
        public ContentId Key => ContentId.Parse("world.location");

        public Type ComponentType
            => throw new InvalidOperationException("Adversarial metadata failure.");

        public string Write(object component)
            => throw new InvalidOperationException("Adversarial metadata failure.");

        public Result<object> Read(string json)
            => throw new InvalidOperationException("Adversarial metadata failure.");
    }

    private static EntityId Zone(
        EntityStore store,
        Guid id,
        string name,
        ZoneBounds bounds,
        EntityId? parent = null)
        => Entity(store, id, new Zone(name, bounds, parent));

    private static EntityId Region(
        EntityStore store,
        Guid id,
        string name,
        ZoneBounds bounds,
        IReadOnlyList<EntityId> zones,
        EntityId? parent = null)
        => Entity(store, id, new WorldRegion(name, bounds, parent) { Zones = [.. zones] });

    private static EntityId Entity(
        EntityStore store,
        Guid id,
        params IEntityComponent[] components)
    {
        var entity = new EntityId(id);
        Assert.True(store.AddEntity(entity).IsSuccess);
        foreach (var component in components)
            Assert.True(store.AddComponent(entity, component.GetType(), component).IsSuccess);
        return entity;
    }
}
