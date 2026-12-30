using System.Collections.Immutable;
using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.World;

namespace Libert.Composition.Tests;

public sealed class SocialContentFactoryTests
{
    [Fact]
    public void Materialize_CreatesStableFamiliesCharactersAndPlayerMembership()
    {
        var store = new EntityStore();
        _ = Zones.Create(store, "plain", new ZoneBounds(0, 0, 100, 100));
        var player = CharacterFactory.Create(store, "player", new SimulationInstant(0)).Value;
        var world = World(
            Family("test.family.dawn", "Dawn",
                Character("test.character.ayla", "Ayla", FamilyRole.Head, 15, 15),
                Character("test.character.tor", "Tor", FamilyRole.Member, 20, 20)),
            Family("test.family.dusk", "Dusk",
                Character("test.character.nara", "Nara", FamilyRole.Member, 70, 70)),
            playerFamily: Id("test.family.dawn"), playerRole: FamilyRole.Member);

        var result = SocialContentFactory.Materialize(
            store, world, player, new SimulationInstant(0),
            definitionVersion: 7, walkerSpeed: 8);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(7, store.Count);
        var dawn = result.Value.Families[Id("test.family.dawn")];
        var ayla = result.Value.Characters[Id("test.character.ayla")];
        Assert.Equal(FamilyRole.Head, Families.Membership(store, ayla).Value.Role);
        Assert.Equal(dawn, Families.Membership(store, player).Value.Family);
        Assert.Equal(FamilyRole.Member, Families.Membership(store, player).Value.Role);
        Assert.Equal(new WorldPosition(15, 15), store.Get<Location>(ayla).Value.Position);
        Assert.Equal(8, store.Get<Libert.AI.Walker>(ayla).Value.SpeedPerSecond);
        Assert.Equal(Id("test.character.ayla"), store.GetEntity(ayla).Value.DefinitionId);
        Assert.Equal(7, store.GetEntity(ayla).Value.DefinitionVersion);
        Assert.Equal(Id("test.family.dawn"), store.GetEntity(dawn).Value.DefinitionId);
    }

    [Fact]
    public void Materialize_RefusesAnOutsidePositionWithoutCreatingSocialEntities()
    {
        var store = new EntityStore();
        _ = Zones.Create(store, "plain", new ZoneBounds(0, 0, 100, 100));
        var player = CharacterFactory.Create(store, "player", new SimulationInstant(0)).Value;
        var world = World(Family("test.family.bad", "Bad",
            Character("test.character.bad", "Bad", FamilyRole.Member, 200, 200)));
        var before = store.Count;

        var result = SocialContentFactory.Materialize(
            store, world, player, new SimulationInstant(0));

        Assert.True(result.IsFailure);
        Assert.Equal("world.no_zone", result.Error?.Code);
        Assert.Equal(before, store.Count);
        Assert.Empty(store.With<Family>());
    }

    [Fact]
    public void Materialize_RefusesABlockedStartingPositionWithoutCreatingSocialEntities()
    {
        var store = new EntityStore();
        var plain = Zones.Create(store, "plain", new ZoneBounds(0, 0, 100, 100)).Value;
        _ = Zones.Create(store, "water", new ZoneBounds(10, 10, 20, 20), plain,
            blocksMovement: true, terrain: TerrainKind.Water);
        var player = CharacterFactory.Create(store, "player", new SimulationInstant(0)).Value;
        var world = World(Family("test.family.bad", "Bad",
            Character("test.character.bad", "Bad", FamilyRole.Member, 15, 15)));
        var before = store.Count;

        var result = SocialContentFactory.Materialize(
            store, world, player, new SimulationInstant(0));

        Assert.True(result.IsFailure);
        Assert.Equal("content.incompatible_content", result.Error?.Code);
        Assert.Equal(before, store.Count);
        Assert.Empty(store.With<Family>());
    }

    [Fact]
    public void Materialize_RefusesAPlayerWhoAlreadyHasAFamily()
    {
        var store = new EntityStore();
        _ = Zones.Create(store, "plain", new ZoneBounds(0, 0, 100, 100));
        var player = CharacterFactory.Create(store, "player", new SimulationInstant(0)).Value;
        var existing = Families.Create(store, "Existing").Value;
        Assert.True(Families.Join(store, player, existing, FamilyRole.Head).IsSuccess);
        var world = World([Family("test.family.new", "New")],
            playerFamily: Id("test.family.new"), playerRole: FamilyRole.Member);
        var before = store.Count;

        var result = SocialContentFactory.Materialize(
            store, world, player, new SimulationInstant(0));

        Assert.True(result.IsFailure);
        Assert.Equal("family.exists", result.Error?.Code);
        Assert.Equal(before, store.Count);
        Assert.Equal(existing, Families.Membership(store, player).Value.Family);
        Assert.Single(store.With<Family>());
    }

    [Fact]
    public void Materialize_RollsBackEarlierFamiliesWhenTheIdFactoryCollides()
    {
        var zoneId = EntityId.New();
        var playerId = EntityId.New();
        var familyA = EntityId.New();
        var characterA = EntityId.New();
        var ids = new Queue<EntityId>([zoneId, playerId, familyA, characterA, zoneId]);
        var store = new EntityStore(() => ids.Dequeue());
        _ = Zones.Create(store, "plain", new ZoneBounds(0, 0, 100, 100));
        var player = CharacterFactory.Create(store, "player", new SimulationInstant(0)).Value;
        Assert.Equal(playerId, player);
        var world = World(
            Family("test.family.a", "A", Character("test.character.a", "A", FamilyRole.Member, 10, 10)),
            Family("test.family.b", "B", Character("test.character.b", "B", FamilyRole.Member, 20, 20)));
        var before = store.Count;

        var result = SocialContentFactory.Materialize(
            store, world, player, new SimulationInstant(0));

        Assert.True(result.IsFailure);
        Assert.Equal("entity.duplicate_id", result.Error?.Code);
        Assert.Equal(before, store.Count);
        Assert.Empty(store.With<Family>());
        Assert.Single(store.With<CharacterIdentity>());
        Assert.True(store.Contains(familyA) == false);
        Assert.True(store.Contains(characterA) == false);
    }

    [Fact]
    public void MaterializedFamilies_RefuseContradictoryAndDuplicateCommands()
    {
        var store = new EntityStore();
        _ = Zones.Create(store, "plain", new ZoneBounds(0, 0, 100, 100));
        var player = CharacterFactory.Create(store, "player", new SimulationInstant(0)).Value;
        var world = World(
            Family("test.family.a", "A"), Family("test.family.b", "B"),
            Family("test.family.c", "C"), playerFamily: Id("test.family.a"),
            playerRole: FamilyRole.Member);
        var materialized = SocialContentFactory.Materialize(
            store, world, player, new SimulationInstant(0));
        Assert.True(materialized.IsSuccess, materialized.Error?.Message);
        var a = materialized.Value.Families[Id("test.family.a")];
        var b = materialized.Value.Families[Id("test.family.b")];
        var c = materialized.Value.Families[Id("test.family.c")];
        var now = new SimulationInstant(10);

        Assert.True(Alliances.Form(store, a, b, now).IsSuccess);
        Assert.Equal("alliance.exists", Alliances.Form(store, b, a, now).Error?.Code);
        Assert.Equal("conflict.allied", Conflicts.Declare(store, a, b, now).Error?.Code);
        Assert.True(Conflicts.Declare(store, a, c, now).IsSuccess);
        Assert.Equal("conflict.exists", Conflicts.Declare(store, c, a, now).Error?.Code);
        Assert.Equal("alliance.conflict", Alliances.Form(store, a, c, now).Error?.Code);
        Assert.True(Conflicts.Resolve(store, a, c, now).IsSuccess);
        Assert.True(Alliances.Dissolve(store, a, b, now).IsSuccess);
        Assert.True(Conflicts.Declare(store, a, b, now).IsSuccess);
    }

    private static WorldContentDefinitions World(
        params WorldFamilyDefinition[] families)
        => World(families, null, null);

    private static WorldContentDefinitions World(
        WorldFamilyDefinition[] families, ContentId? playerFamily, FamilyRole? playerRole)
        => new(ImmutableArray<WorldScaleDefinition>.Empty,
            ImmutableArray<WorldZoneDefinition>.Empty,
            ImmutableArray<WorldRegionDefinition>.Empty)
        {
            Families = families.ToImmutableArray(),
            PlayerFamily = playerFamily,
            PlayerRole = playerRole
        };

    private static WorldContentDefinitions World(
        WorldFamilyDefinition first, WorldFamilyDefinition second,
        ContentId? playerFamily = null, FamilyRole? playerRole = null)
        => World([first, second], playerFamily, playerRole);

    private static WorldContentDefinitions World(
        WorldFamilyDefinition first, WorldFamilyDefinition second,
        WorldFamilyDefinition third, ContentId? playerFamily = null,
        FamilyRole? playerRole = null)
        => World([first, second, third], playerFamily, playerRole);

    private static WorldFamilyDefinition Family(
        string id, string name, params WorldCharacterDefinition[] members)
        => new(Id(id), name, members.ToImmutableArray());

    private static WorldCharacterDefinition Character(
        string id, string name, FamilyRole role, long x, long y)
        => new(Id(id), name, role, new WorldPosition(x, y), true);

    private static ContentId Id(string value) => ContentId.Parse(value);
}
