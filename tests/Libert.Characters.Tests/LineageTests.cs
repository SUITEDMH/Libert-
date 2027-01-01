using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class LineageTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    [Fact]
    public void AddParent_RecordsTheLinksInOrder()
    {
        var (store, child) = OneCharacter();
        var mother = CharacterFactory.Create(store, "Nara", BornAt).Value;
        var father = CharacterFactory.Create(store, "Ken", BornAt).Value;

        Assert.True(Lineage.AddParent(store, child, mother).IsSuccess);
        Assert.True(Lineage.AddParent(store, child, father,
            ParentKind.Adoptive).IsSuccess);

        var links = Lineage.Parents(store, child).Value;
        Assert.Equal([mother, father], links.Select(link => link.Parent));
        Assert.Equal(ParentKind.Biological, links[0].Kind);
        Assert.Equal(ParentKind.Adoptive, links[1].Kind);
    }

    [Fact]
    public void AddParent_RefusesInvalidLinks()
    {
        var (store, child) = OneCharacter();
        var mother = CharacterFactory.Create(store, "Nara", BornAt).Value;
        var bare = store.Create().Value;

        Assert.Equal("lineage.invalid_kind",
            Lineage.AddParent(store, child, mother, (ParentKind)9).Error?.Code);
        Assert.Equal("lineage.self",
            Lineage.AddParent(store, child, child).Error?.Code);
        Assert.Equal("entity.unknown",
            Lineage.AddParent(store, new EntityId(Guid.NewGuid()), mother)
                .Error?.Code);
        Assert.Equal("entity.unknown",
            Lineage.AddParent(store, child, new EntityId(Guid.NewGuid()))
                .Error?.Code);
        Assert.Equal("lineage.not_a_character",
            Lineage.AddParent(store, bare, mother).Error?.Code);
        Assert.Equal("lineage.not_a_character",
            Lineage.AddParent(store, child, bare).Error?.Code);

        Assert.True(Lineage.AddParent(store, child, mother).IsSuccess);
        Assert.Equal("lineage.exists",
            Lineage.AddParent(store, child, mother, ParentKind.Adoptive)
                .Error?.Code);
        Assert.Single(Lineage.Parents(store, child).Value);
    }

    [Fact]
    public void RemoveParent_ForgetsTheLink()
    {
        var (store, child) = OneCharacter();
        var mother = CharacterFactory.Create(store, "Nara", BornAt).Value;
        Assert.True(Lineage.AddParent(store, child, mother).IsSuccess);

        Assert.True(Lineage.RemoveParent(store, child, mother).IsSuccess);

        Assert.Empty(Lineage.Parents(store, child).Value);
        Assert.Equal("lineage.missing",
            Lineage.RemoveParent(store, child, mother).Error?.Code);
        Assert.Equal("entity.unknown",
            Lineage.RemoveParent(store, new EntityId(Guid.NewGuid()), mother)
                .Error?.Code);
    }

    [Fact]
    public void Parents_WithoutComponent_AreEmpty()
    {
        var (store, child) = OneCharacter();

        Assert.True(Lineage.Parents(store, child).IsSuccess);
        Assert.Empty(Lineage.Parents(store, child).Value);
    }

    [Fact]
    public void Children_FindsOnlyTheOffspringInCreationOrder()
    {
        var (store, mother) = OneCharacter();
        var first = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        var stranger = CharacterFactory.Create(store, "Tor", BornAt).Value;
        var second = CharacterFactory.Create(store, "Kael", BornAt).Value;
        Assert.True(Lineage.AddParent(store, first, mother).IsSuccess);
        Assert.True(Lineage.AddParent(store, second, mother).IsSuccess);

        Assert.Equal(new[] { first, second },
            Lineage.Children(store, mother).Value.ToArray());
        Assert.Empty(Lineage.Children(store, stranger).Value);
    }

    [Fact]
    public void Codec_RoundTripsTheParentage()
    {
        var codec = new ParentageCodec();
        var component = new Parentage(
        [
            new ParentLink(EntityId.New(), ParentKind.Biological),
            new ParentLink(EntityId.New(), ParentKind.Guardian)
        ]);

        var read = codec.Read(codec.Write(component));

        Assert.True(read.IsSuccess);
        Assert.Equal(component.Links.ToArray(), read.Value.Links.ToArray());
        Assert.Equal(ContentId.Parse("character.parentage"), codec.Key);
    }

    [Fact]
    public void Codec_WriteRefusesLinksTheRulesWouldRefuse()
    {
        var codec = new ParentageCodec();

        // An invalid value must fail the save now, not poison it for later.
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Parentage(
                [new ParentLink(EntityId.New(), (ParentKind)9)])));
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Parentage(
                [new ParentLink(default, ParentKind.Biological)])));
        var parent = EntityId.New();
        Assert.Throws<InvalidOperationException>(
            () => codec.Write(new Parentage(
                [new ParentLink(parent, ParentKind.Biological),
                 new ParentLink(parent, ParentKind.Guardian)])));
        Assert.NotNull(codec.Write(new Parentage(
            [new ParentLink(EntityId.New(), ParentKind.Biological)])));
    }

    [Fact]
    public void Codec_ReadRefusesShapesTheRulesWouldRefuse()
    {
        var codec = new ParentageCodec();
        var parent = EntityId.New();

        Assert.Equal("character.parentage_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("character.parentage_invalid",
            codec.Read("{}").Error?.Code);
        Assert.Equal("character.parentage_invalid",
            codec.Read("{\"parents\":[{\"parent\":\"nope\",\"kind\":0}]}")
                .Error?.Code);
        Assert.Equal("character.parentage_invalid",
            codec.Read("{\"parents\":[{\"parent\":\"" + Guid.Empty
                + "\",\"kind\":0}]}").Error?.Code);
        Assert.Equal("character.parentage_invalid",
            codec.Read("{\"parents\":[{\"parent\":\"" + parent
                + "\",\"kind\":7}]}").Error?.Code);
        Assert.Equal("character.parentage_invalid",
            codec.Read("{\"parents\":[" +
                "{\"parent\":\"" + parent + "\",\"kind\":0}," +
                "{\"parent\":\"" + parent + "\",\"kind\":1}]}")
                .Error?.Code);
    }

    [Fact]
    public void AddParent_RefusesToCloseAParentageCycle()
    {
        var (store, child) = OneCharacter();
        var parent = CharacterFactory.Create(store, "Nara", BornAt).Value;

        Assert.True(Lineage.AddParent(store, child, parent).IsSuccess);

        var refused = Lineage.AddParent(store, parent, child);

        Assert.Equal("lineage.cycle", refused.Error?.Code);
        Assert.Empty(Lineage.Parents(store, parent).Value);
    }

    [Fact]
    public void AddParent_RefusesALongerParentageCycle()
    {
        var (store, child) = OneCharacter();
        var parent = CharacterFactory.Create(store, "Nara", BornAt).Value;
        var grandparent = CharacterFactory.Create(store, "Ken", BornAt).Value;
        Assert.True(Lineage.AddParent(store, child, parent).IsSuccess);
        Assert.True(Lineage.AddParent(store, parent, grandparent).IsSuccess);

        var refused = Lineage.AddParent(store, grandparent, child);

        Assert.Equal("lineage.cycle", refused.Error?.Code);
        Assert.Empty(Lineage.Parents(store, grandparent).Value);
        Assert.Equal(parent,
            Lineage.Parents(store, child).Value[0].Parent);
    }

    private static (EntityStore Store, EntityId Child) OneCharacter()
    {
        var store = new EntityStore();
        var child = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        return (store, child);
    }
}
