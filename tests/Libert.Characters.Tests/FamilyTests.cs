using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class FamilyTests
{
    private static readonly SimulationInstant BornAt =
        new(TimeSpan.TicksPerSecond);

    [Fact]
    public void Create_MakesAFamilyEntityWithName()
    {
        var store = new EntityStore();

        var family = Families.Create(store, "  The Dawn Clan  ");

        Assert.True(family.IsSuccess);
        Assert.Equal(1, store.Count);
        Assert.Equal("The Dawn Clan",
            store.Get<Family>(family.Value).Value.Name);
    }

    [Fact]
    public void Create_WithABlankName_IsRefused()
    {
        var store = new EntityStore();

        Assert.Equal("family.invalid_name",
            Families.Create(store, "   ").Error?.Code);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Join_AddsTheMembershipWithItsRole()
    {
        var (store, ayla) = TwoCharacters();
        var family = Families.Create(store, "Dawn").Value;

        Assert.True(Families.Join(store, ayla, family).IsSuccess);
        Assert.Equal(family, Families.Membership(store, ayla).Value.Family);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, ayla).Value.Role);

        var tor = CharacterFactory.Create(store, "Tor", BornAt).Value;
        Assert.True(Families.Join(store, tor, family, FamilyRole.Head).IsSuccess);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, tor).Value.Role);
    }

    [Fact]
    public void Join_RefusesInvalidMemberships()
    {
        var (store, ayla) = TwoCharacters();
        var family = Families.Create(store, "Dawn").Value;
        var bare = store.Create().Value;

        Assert.Equal("family.invalid_role",
            Families.Join(store, ayla, family, (FamilyRole)9).Error?.Code);
        Assert.Equal("entity.unknown",
            Families.Join(store, ayla, new EntityId(Guid.NewGuid()))
                .Error?.Code);
        Assert.Equal("family.not_a_family",
            Families.Join(store, ayla, bare).Error?.Code);
        Assert.Equal("family.invalid_member",
            Families.Join(store, family, family).Error?.Code);
        Assert.Equal("entity.unknown",
            Families.Join(store, new EntityId(Guid.NewGuid()), family)
                .Error?.Code);

        Assert.True(Families.Join(store, ayla, family).IsSuccess);
        Assert.Equal("family.exists",
            Families.Join(store, ayla, family, FamilyRole.Head).Error?.Code);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, ayla).Value.Role);
    }

    [Fact]
    public void Leave_RemovesTheMembership()
    {
        var (store, ayla) = TwoCharacters();
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, ayla, family).IsSuccess);

        Assert.True(Families.Leave(store, ayla).IsSuccess);

        Assert.Equal("family.not_member",
            Families.Membership(store, ayla).Error?.Code);
        Assert.Equal("family.not_member",
            Families.Leave(store, ayla).Error?.Code);
        Assert.Equal("entity.unknown",
            Families.Leave(store, new EntityId(Guid.NewGuid())).Error?.Code);
    }

    [Fact]
    public void Members_ListsTheMembersInCreationOrder()
    {
        var (store, ayla) = TwoCharacters();
        var tor = CharacterFactory.Create(store, "Tor", BornAt).Value;
        var kael = CharacterFactory.Create(store, "Kael", BornAt).Value;
        var dawn = Families.Create(store, "Dawn").Value;
        var dusk = Families.Create(store, "Dusk").Value;
        Assert.True(Families.Join(store, ayla, dawn).IsSuccess);
        Assert.True(Families.Join(store, kael, dawn, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, tor, dusk).IsSuccess);

        Assert.Equal(new[] { ayla, kael },
            Families.Members(store, dawn).Value.ToArray());
        Assert.Equal(new[] { tor },
            Families.Members(store, dusk).Value.ToArray());
        Assert.Empty(Families.Members(store, new EntityId(Guid.NewGuid())).Value);
    }

    [Fact]
    public void JoinLeave_LongRunKeepsMembershipFreeOfDrift()
    {
        var (store, ayla) = TwoCharacters();
        var family = Families.Create(store, "Dawn").Value;

        for (var iteration = 0; iteration < 10_000; iteration++)
        {
            Assert.True(Families.Join(store, ayla, family).IsSuccess);
            Assert.Equal(family, Families.Membership(store, ayla).Value.Family);
            Assert.True(Families.Leave(store, ayla).IsSuccess);
        }

        Assert.Equal("family.not_member", Families.Membership(store, ayla).Error?.Code);
        Assert.Empty(Families.Members(store, family).Value);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void FamilyCodec_RoundTripsAndRefusesInvalidNames()
    {
        var codec = new FamilyCodec();

        var read = codec.Read(codec.Write(new Family("Dawn")));

        Assert.True(read.IsSuccess);
        Assert.Equal(new Family("Dawn"), read.Value);
        Assert.Equal(ContentId.Parse("family.name"), codec.Key);
        Assert.Equal("family.name_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("family.name_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("family.name_invalid",
            codec.Read("{\"name\":\"  \"}").Error?.Code);
    }

    [Fact]
    public void Codecs_RefuseValuesTheRulesWouldRefuse()
    {
        // An invalid value must fail the save now, not poison it for later.
        Assert.Throws<InvalidOperationException>(
            () => new FamilyCodec().Write(new Family("  ")));
        Assert.Throws<InvalidOperationException>(
            () => new FamilyMembershipCodec().Write(
                new FamilyMembership(default, FamilyRole.Member)));
        Assert.Throws<InvalidOperationException>(
            () => new FamilyMembershipCodec().Write(
                new FamilyMembership(EntityId.New(), (FamilyRole)9)));

        var read = new FamilyCodec().Read("{\"name\":\"  Dawn  \"}");
        Assert.True(read.IsSuccess);
        Assert.Equal("Dawn", read.Value.Name);
    }

    [Fact]
    public void MembershipCodec_RoundTripsAndRefusesInvalidRoles()
    {
        var codec = new FamilyMembershipCodec();
        var family = EntityId.New();

        var read = codec.Read(codec.Write(
            new FamilyMembership(family, FamilyRole.Head)));

        Assert.True(read.IsSuccess);
        Assert.Equal(new FamilyMembership(family, FamilyRole.Head), read.Value);
        Assert.Equal(ContentId.Parse("character.family"), codec.Key);
        Assert.Equal("family.membership_invalid",
            codec.Read("not json").Error?.Code);
        Assert.Equal("family.membership_invalid",
            codec.Read("{\"role\":0}").Error?.Code);
        Assert.Equal("family.membership_invalid",
            codec.Read("{\"family\":\"nope\",\"role\":0}").Error?.Code);
        Assert.Equal("family.membership_invalid",
            codec.Read("{\"family\":\"" + Guid.Empty + "\",\"role\":0}")
                .Error?.Code);
        Assert.Equal("family.membership_invalid",
            codec.Read("{\"family\":\"" + family + "\",\"role\":9}")
                .Error?.Code);
    }

    private static (EntityStore Store, EntityId Ayla) TwoCharacters()
    {
        var store = new EntityStore();
        var ayla = CharacterFactory.Create(store, "Ayla", BornAt).Value;
        return (store, ayla);
    }
}
