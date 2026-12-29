using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class AlliancesTests
{
    private static readonly SimulationInstant FormedAt = new(10);

    [Fact]
    public void Form_CreatesASymmetricAllianceAndQueuesTheEvent()
    {
        var (store, a, b, _) = ThreeFamilies();
        var dispatcher = new DomainEventDispatcher();
        FamilyAllianceFormed? heard = null;
        using var subscription = dispatcher.Subscribe<FamilyAllianceFormed>(
            "test", 0, formed => heard = formed);

        Assert.False(Alliances.AreAllied(store, a, b).Value);
        var result = Alliances.Form(
            store, a, b, FormedAt, dispatcher, SessionId.New());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(Alliances.AreAllied(store, a, b).Value);
        Assert.True(Alliances.AreAllied(store, b, a).Value);
        Assert.Equal([b], Alliances.Allies(store, a).Value.ToArray());
        Assert.Equal([a], Alliances.Allies(store, b).Value.ToArray());
        var link = Assert.Single(store.Get<FamilyAlliances>(a).Value.Links);
        Assert.Equal(b, link.OtherFamily);
        Assert.Equal(FormedAt, link.FormedAt);
        Assert.Null(heard);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal(a, heard!.Family);
        Assert.Equal(b, heard.OtherFamily);
    }

    [Fact]
    public void Form_SupportsSeveralAlliesWithoutDuplicatingIncomingOnes()
    {
        var (store, a, b, c) = ThreeFamilies();

        Assert.True(Alliances.Form(store, a, b, FormedAt).IsSuccess);
        Assert.True(Alliances.Form(store, a, c, FormedAt).IsSuccess);
        Assert.True(Alliances.Form(store, b, c, FormedAt).IsSuccess);

        Assert.Equal([b, c], Alliances.Allies(store, a).Value.ToArray());
        Assert.Equal([a, c], Alliances.Allies(store, b).Value.ToArray());
        Assert.Equal([a, b], Alliances.Allies(store, c).Value.ToArray());
        Assert.True(Alliances.AreAllied(store, c, a).Value);
    }

    [Fact]
    public void Form_RefusesInvalidOrDuplicateAlliancesWithoutAddingLinks()
    {
        var (store, a, b, _) = ThreeFamilies();
        var bare = store.Create().Value;

        Assert.Equal("alliance.self",
            Alliances.Form(store, a, a, FormedAt).Error?.Code);
        Assert.Equal("entity.unknown",
            Alliances.Form(store, a, EntityId.New(), FormedAt).Error?.Code);
        Assert.Equal("family.not_a_family",
            Alliances.Form(store, a, bare, FormedAt).Error?.Code);
        Assert.Equal("alliance.invalid_instant",
            Alliances.Form(store, a, b, new SimulationInstant(-1)).Error?.Code);

        Assert.True(Alliances.Form(store, a, b, FormedAt).IsSuccess);
        Assert.Equal("alliance.exists",
            Alliances.Form(store, a, b, FormedAt).Error?.Code);
        Assert.Equal("alliance.exists",
            Alliances.Form(store, b, a, FormedAt).Error?.Code);
        Assert.Single(store.Get<FamilyAlliances>(a).Value.Links);
    }

    [Fact]
    public void Dissolve_WorksFromEitherSideAndEmitsOnce()
    {
        var (store, a, b, _) = ThreeFamilies();
        Assert.True(Alliances.Form(store, a, b, FormedAt).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        var dissolved = 0;
        FamilyAllianceDissolved? heard = null;
        using var subscription = dispatcher.Subscribe<FamilyAllianceDissolved>(
            "test", 0, value => { dissolved++; heard = value; });
        var at = new SimulationInstant(20);

        Assert.True(Alliances.Dissolve(
            store, b, a, at, dispatcher, SessionId.New()).IsSuccess);
        var missing = Alliances.Dissolve(
            store, a, b, at, dispatcher, SessionId.New());
        Assert.True(missing.IsFailure);
        Assert.Equal("alliance.missing", missing.Error?.Code);
        Assert.Empty(dispatcher.DispatchPending());

        Assert.Equal(1, dissolved);
        Assert.NotNull(heard);
        Assert.Equal(b, heard!.Family);
        Assert.Equal(a, heard.OtherFamily);
        Assert.False(Alliances.AreAllied(store, a, b).Value);
        Assert.False(Alliances.AreAllied(store, b, a).Value);
        Assert.Empty(Alliances.Allies(store, a).Value);
    }

    [Fact]
    public void Dissolve_RefusesAmbiguousDuplicateStorageWithoutChangingIt()
    {
        var (store, a, b, _) = ThreeFamilies();
        Assert.True(Alliances.Form(store, a, b, FormedAt).IsSuccess);
        Assert.True(store.Set(b, new FamilyAlliances(
        [
            new FamilyAllianceLink(a, FormedAt),
        ])).IsSuccess);

        var result = Alliances.Dissolve(store, a, b, new SimulationInstant(20));

        Assert.Equal("alliance.ambiguous", result.Error?.Code);
        Assert.True(Alliances.AreAllied(store, a, b).Value);
        Assert.Single(store.Get<FamilyAlliances>(a).Value.Links);
        Assert.Single(store.Get<FamilyAlliances>(b).Value.Links);
    }

    [Fact]
    public void FamilyAlliancesCodec_RoundTripsAndRefusesInvalidValues()
    {
        var codec = new FamilyAlliancesCodec();
        var otherA = EntityId.New();
        var otherB = EntityId.New();
        var value = new FamilyAlliances(
        [
            new FamilyAllianceLink(otherA, FormedAt),
            new FamilyAllianceLink(otherB, new SimulationInstant(20)),
        ]);

        var read = codec.Read(codec.Write(value));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(value.Links.ToArray(), read.Value.Links.ToArray());
        Assert.Equal(ContentId.Parse("family.alliances"), codec.Key);
        Assert.Equal("family.alliances_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("family.alliances_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("family.alliances_invalid", codec.Read(
            "{\"alliances\":[{\"other\":\"" + Guid.Empty + "\",\"formedAt\":0}]}")
            .Error?.Code);
        Assert.Equal("family.alliances_invalid", codec.Read(
            "{\"alliances\":[{\"other\":\"" + otherA + "\",\"formedAt\":-1}]}")
            .Error?.Code);
        Assert.Equal("family.alliances_invalid", codec.Read(
            "{\"alliances\":[" +
            "{\"other\":\"" + otherA + "\",\"formedAt\":0}," +
            "{\"other\":\"" + otherA + "\",\"formedAt\":1}]}")
            .Error?.Code);
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new FamilyAlliances([new FamilyAllianceLink(default, FormedAt)])));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new FamilyAlliances(
            [
                new FamilyAllianceLink(otherA, FormedAt),
                new FamilyAllianceLink(otherA, FormedAt),
            ])));
    }

    private static (EntityStore Store, EntityId A, EntityId B, EntityId C)
        ThreeFamilies()
    {
        var store = new EntityStore();
        var a = Families.Create(store, "Dawn").Value;
        var b = Families.Create(store, "Dusk").Value;
        var c = Families.Create(store, "Ember").Value;
        return (store, a, b, c);
    }
}
