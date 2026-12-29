using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

/// <summary>
/// Adversarial coverage for the guard role: it is a family role, not a
/// lineage kind, and it cannot bypass the single-head or heir-eligibility
/// rules.
/// </summary>
public sealed class FamilyGuardTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void Join_GuardianIsDistinctFromLineageTutelle()
    {
        var (store, family, head, guardian) = GuardianFamily();
        var child = CharacterFactory.Create(store, "Child", BornAt).Value;

        Assert.True(Lineage.AddParent(
            store, child, guardian, ParentKind.Guardian).IsSuccess);

        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Guardian,
            Families.Membership(store, guardian).Value.Role);
        var parent = Assert.Single(Lineage.Parents(store, child).Value);
        Assert.Equal(guardian, parent.Parent);
        Assert.Equal(ParentKind.Guardian, parent.Kind);
        Assert.Equal(family, Families.Membership(store, guardian).Value.Family);
    }

    [Fact]
    public void MembershipCodec_RoundTripsGuardianAndRejectsUnknownRoles()
    {
        var codec = new FamilyMembershipCodec();
        var family = EntityId.New();
        var value = new FamilyMembership(family, FamilyRole.Guardian);

        var read = codec.Read(codec.Write(value));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(value, read.Value);
        Assert.Equal("family.membership_invalid", codec.Read(
            "{\"family\":\"" + family + "\",\"role\":255}").Error?.Code);
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new FamilyMembership(family, (FamilyRole)255)));
    }

    [Fact]
    public void Join_SeveralGuardians_DoNotBypassTheSingleHeadRule()
    {
        var (store, family, _, _) = GuardianFamily();
        var secondGuardian = CharacterFactory.Create(
            store, "Second guardian", BornAt).Value;
        var otherHead = CharacterFactory.Create(store, "Other head", BornAt).Value;

        Assert.True(Families.Join(
            store, secondGuardian, family, FamilyRole.Guardian).IsSuccess);
        Assert.Equal(3, Families.Members(store, family).Value.Length);
        Assert.Equal("family.head_exists",
            Families.Join(store, otherHead, family, FamilyRole.Head).Error?.Code);
        Assert.Equal("entity.component_missing",
            store.Get<FamilyMembership>(otherHead).Error?.Code);
    }

    [Fact]
    public void Transfer_GuardianHeir_PromotesWithoutRewritingTutelle()
    {
        var (store, family, head, guardian) = GuardianFamily();
        var child = CharacterFactory.Create(store, "Child", BornAt).Value;
        Assert.True(Lineage.AddParent(
            store, child, guardian, ParentKind.Guardian).IsSuccess);
        Assert.True(Succession.Designate(
            store, family, guardian, BornAt).IsSuccess);
        var at = new SimulationInstant(10);
        Assert.True(History.Add(store, head, at,
            CharacterLife.DeathKind).IsSuccess);

        Assert.True(Succession.TransferOnDeath(store, head, at).IsSuccess);

        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, guardian).Value.Role);
        Assert.Equal(ParentKind.Guardian,
            Assert.Single(Lineage.Parents(store, child).Value).Kind);
        Assert.Null(Succession.Designation(store, family).Value);
    }

    [Fact]
    public void Transfer_DepartedGuardian_IsVacancyNotSilentPromotion()
    {
        var (store, family, head, guardian) = GuardianFamily();
        Assert.True(Succession.Designate(
            store, family, guardian, BornAt).IsSuccess);
        Assert.True(Families.Leave(store, guardian).IsSuccess);
        var at = new SimulationInstant(10);
        Assert.True(History.Add(store, head, at,
            CharacterLife.DeathKind).IsSuccess);

        Assert.True(Succession.TransferOnDeath(store, head, at).IsSuccess);

        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Null(Succession.Designation(store, family).Value);
        Assert.Contains(History.Entries(store, head).Value,
            entry => entry.Kind == Succession.HeadVacantKind);
    }

    private static (EntityStore Store, EntityId Family, EntityId Head, EntityId Guardian)
        GuardianFamily()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head", BornAt).Value;
        var guardian = CharacterFactory.Create(store, "Guardian", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(
            store, guardian, family, FamilyRole.Guardian).IsSuccess);
        return (store, family, head, guardian);
    }
}
