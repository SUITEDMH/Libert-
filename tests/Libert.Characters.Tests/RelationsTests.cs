using System.Collections.Immutable;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class RelationsTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    [Fact]
    public void Add_CreatesTheComponentAndTheLink()
    {
        var (store, ayla, tor) = TwoCharacters();

        var result = Relations.Add(store, ayla, tor, RelationKind.Friend, 80);

        Assert.True(result.IsSuccess);
        var link = Assert.Single(Relations.Outgoing(store, ayla).Value);
        Assert.Equal(tor, link.Other);
        Assert.Equal(RelationKind.Friend, link.Kind);
        Assert.Equal(80, link.Strength);
        Assert.Empty(Relations.Outgoing(store, tor).Value);
    }

    [Fact]
    public void Add_AppendsLinksInOrder()
    {
        var (store, ayla, tor) = TwoCharacters();
        var third = CharacterFactory.Create(store, "Kael", BornAt).Value;

        Assert.True(Relations.Add(store, ayla, tor, RelationKind.Friend).IsSuccess);
        Assert.True(Relations.Add(store, ayla, third, RelationKind.Enemy, 30).IsSuccess);

        Assert.Equal([tor, third],
            Relations.Outgoing(store, ayla).Value.Select(link => link.Other));
    }

    [Fact]
    public void Add_RefusesInvalidLinks()
    {
        var (store, ayla, tor) = TwoCharacters();

        Assert.Equal("entity.unknown",
            Relations.Add(store, ayla, new EntityId(Guid.NewGuid()),
                RelationKind.Friend).Error?.Code);
        Assert.Equal("entity.unknown",
            Relations.Add(store, new EntityId(Guid.NewGuid()), tor,
                RelationKind.Friend).Error?.Code);
        Assert.Equal("relation.self",
            Relations.Add(store, ayla, ayla, RelationKind.Friend).Error?.Code);
        Assert.Equal("relation.invalid_kind",
            Relations.Add(store, ayla, tor, (RelationKind)99).Error?.Code);
        Assert.Equal("relation.invalid_strength",
            Relations.Add(store, ayla, tor, RelationKind.Friend, -1).Error?.Code);
        Assert.Equal("relation.invalid_strength",
            Relations.Add(store, ayla, tor, RelationKind.Friend, 101).Error?.Code);

        Assert.True(Relations.Add(store, ayla, tor, RelationKind.Friend).IsSuccess);
        Assert.Equal("relation.exists",
            Relations.Add(store, ayla, tor, RelationKind.Enemy).Error?.Code);
        Assert.Empty(Relations.Outgoing(store, tor).Value);
    }

    [Fact]
    public void Remove_TakesTheLinkOut()
    {
        var (store, ayla, tor) = TwoCharacters();
        Assert.True(Relations.Add(store, ayla, tor, RelationKind.Friend).IsSuccess);

        Assert.True(Relations.Remove(store, ayla, tor).IsSuccess);

        Assert.Empty(Relations.Outgoing(store, ayla).Value);
        Assert.Equal("relation.missing",
            Relations.Remove(store, ayla, tor).Error?.Code);
        Assert.False(Relations.AreRelated(store, ayla, tor).Value);
    }

    [Fact]
    public void Remove_WithoutAnyRelationsComponent_IsMissing()
    {
        var (store, _, tor) = TwoCharacters();

        Assert.Equal("relation.missing",
            Relations.Remove(store, tor, tor).Error?.Code);
    }

    [Fact]
    public void Remove_UnknownCharacter_IsRefused()
    {
        var (store, _, tor) = TwoCharacters();

        Assert.Equal("entity.unknown",
            Relations.Remove(store, new EntityId(Guid.NewGuid()), tor).Error?.Code);
    }

    [Fact]
    public void Outgoing_WithoutRelationsComponent_IsEmpty()
    {
        var (store, _, tor) = TwoCharacters();

        Assert.True(Relations.Outgoing(store, tor).IsSuccess);
        Assert.Empty(Relations.Outgoing(store, tor).Value);
    }

    [Fact]
    public void AreRelated_DetectsTheDirectedLink()
    {
        var (store, ayla, tor) = TwoCharacters();
        Assert.True(Relations.Add(store, ayla, tor, RelationKind.Enemy).IsSuccess);

        Assert.True(Relations.AreRelated(store, ayla, tor).Value);
        Assert.False(Relations.AreRelated(store, tor, ayla).Value);
    }

    [Fact]
    public void Codec_RoundTripsEveryLink()
    {
        var codec = new SocialRelationsCodec();
        var component = new SocialRelations(
        [
            new RelationLink(EntityId.New(), RelationKind.Friend, 80),
            new RelationLink(EntityId.New(), RelationKind.Enemy, 10),
            new RelationLink(EntityId.New(), RelationKind.Acquaintance, 0)
        ]);

        var read = codec.Read(codec.Write(component));

        Assert.True(read.IsSuccess);
        Assert.Equal(component.Links.ToArray(), read.Value.Links.ToArray());
        Assert.Equal(ContentId.Parse("character.relations"), codec.Key);
    }

    [Fact]
    public void Codec_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new SocialRelationsCodec();
        var target = EntityId.New();

        Assert.Equal("character.relations_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("character.relations_invalid",
            codec.Read("{}").Error?.Code);
        Assert.Equal("character.relations_invalid",
            codec.Read("{\"links\":[{\"other\":\"nope\",\"kind\":1,\"strength\":5}]}")
                .Error?.Code);
        Assert.Equal("character.relations_invalid",
            codec.Read("{\"links\":[{\"other\":\"" + Guid.Empty + "\",\"kind\":1,\"strength\":5}]}")
                .Error?.Code);
        Assert.Equal("character.relations_invalid",
            codec.Read("{\"links\":[{\"other\":\"" + target + "\",\"kind\":9,\"strength\":5}]}")
                .Error?.Code);
        Assert.Equal("character.relations_invalid",
            codec.Read("{\"links\":[{\"other\":\"" + target + "\",\"kind\":1,\"strength\":101}]}")
                .Error?.Code);
        Assert.Equal("character.relations_invalid",
            codec.Read("{\"links\":[" +
                "{\"other\":\"" + target + "\",\"kind\":1,\"strength\":5}," +
                "{\"other\":\"" + target + "\",\"kind\":2,\"strength\":5}]}")
                .Error?.Code);
    }

    private static (EntityStore Store, EntityId Ayla, EntityId Tor) TwoCharacters()
    {
        var store = new EntityStore();
        var ayla = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var tor = CharacterFactory.Create(store, "Tor", BornAt).Value;
        return (store, ayla, tor);
    }
}
