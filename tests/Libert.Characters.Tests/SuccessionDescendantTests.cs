using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class SuccessionDescendantTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void TransferOnDeath_ExplicitHeirWinsOverDescendants()
    {
        var (store, family, head) = FamilyWithHead();
        var designated = AddMember(store, family, "Designated", BornAt);
        var child = AddMember(store, family, "Child", new SimulationInstant(10));
        Assert.True(Lineage.AddParent(
            store, child, head, ParentKind.Biological).IsSuccess);
        Assert.True(Succession.Designate(
            store, family, designated, BornAt).IsSuccess);
        Kill(store, head, new SimulationInstant(20));

        var result = Succession.TransferOnDeath(
            store, head, new SimulationInstant(20));

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertRole(store, designated, FamilyRole.Head);
        AssertRole(store, child, FamilyRole.Member);
        AssertRole(store, head, FamilyRole.Member);
    }

    [Fact]
    public void TransferOnDeath_WithoutDesignation_PromotesOldestDirectChild()
    {
        var (store, family, head) = FamilyWithHead();
        var younger = AddMember(store, family, "Younger", new SimulationInstant(20));
        var older = AddMember(store, family, "Older", new SimulationInstant(10));
        Assert.True(Lineage.AddParent(
            store, younger, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, older, head, ParentKind.Biological).IsSuccess);
        Kill(store, head, new SimulationInstant(30));
        var dispatcher = new DomainEventDispatcher();
        FamilyHeadChanged? changed = null;
        using var subscription = dispatcher.Subscribe<FamilyHeadChanged>(
            "test", 0, value => changed = value);

        var result = Succession.TransferOnDeath(
            store, head, new SimulationInstant(30), dispatcher, SessionId.New());

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertRole(store, older, FamilyRole.Head);
        AssertRole(store, younger, FamilyRole.Member);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(changed);
        Assert.Equal(head, changed!.PreviousHead);
        Assert.Equal(older, changed.NewHead);
        Assert.Null(Succession.Designation(store, family).Value);
    }

    [Fact]
    public void TransferOnDeath_DirectChildrenPrecedeMoreRemoteDescendants()
    {
        var (store, family, head) = FamilyWithHead();
        var direct = AddMember(store, family, "Direct", new SimulationInstant(40));
        var grandchild = AddMember(store, family, "Grandchild", new SimulationInstant(30));
        Assert.True(Lineage.AddParent(
            store, direct, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, grandchild, direct, ParentKind.Adoptive).IsSuccess);
        Kill(store, head, new SimulationInstant(50));

        var result = Succession.TransferOnDeath(
            store, head, new SimulationInstant(50));

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertRole(store, direct, FamilyRole.Head);
        AssertRole(store, grandchild, FamilyRole.Member);
    }

    [Fact]
    public void TransferOnDeath_SameDegreeUsesCreationOrderForEqualBirths()
    {
        var (store, family, head) = FamilyWithHead();
        var first = AddMember(store, family, "First", new SimulationInstant(10));
        var second = AddMember(store, family, "Second", new SimulationInstant(10));
        // Link insertion order is deliberately the reverse of creation order.
        Assert.True(Lineage.AddParent(
            store, second, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, first, head, ParentKind.Biological).IsSuccess);
        Kill(store, head, new SimulationInstant(20));

        Assert.True(Succession.TransferOnDeath(
            store, head, new SimulationInstant(20)).IsSuccess);

        AssertRole(store, first, FamilyRole.Head);
        AssertRole(store, second, FamilyRole.Member);
    }

    [Fact]
    public void TransferOnDeath_AdoptiveDescendantCountsButGuardianLinkDoesNot()
    {
        var (store, family, head) = FamilyWithHead();
        var adopted = AddMember(store, family, "Adopted", new SimulationInstant(10));
        var ward = AddMember(store, family, "Ward", new SimulationInstant(5),
            FamilyRole.Guardian);
        Assert.True(Lineage.AddParent(
            store, adopted, head, ParentKind.Adoptive).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, ward, head, ParentKind.Guardian).IsSuccess);
        Kill(store, head, new SimulationInstant(20));

        Assert.True(Succession.TransferOnDeath(
            store, head, new SimulationInstant(20)).IsSuccess);

        AssertRole(store, adopted, FamilyRole.Head);
        AssertRole(store, ward, FamilyRole.Guardian);
        Assert.Equal(ParentKind.Guardian,
            Assert.Single(Lineage.Parents(store, ward).Value).Kind);
    }

    [Fact]
    public void TransferOnDeath_GuardianRoleCanBePromotedWithoutRewritingTutelle()
    {
        var (store, family, head) = FamilyWithHead();
        var guardian = AddMember(store, family, "Guardian", new SimulationInstant(10),
            FamilyRole.Guardian);
        var ward = AddMember(store, family, "Ward", new SimulationInstant(5));
        Assert.True(Lineage.AddParent(
            store, guardian, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, ward, guardian, ParentKind.Guardian).IsSuccess);
        Kill(store, head, new SimulationInstant(20));

        Assert.True(Succession.TransferOnDeath(
            store, head, new SimulationInstant(20)).IsSuccess);

        AssertRole(store, guardian, FamilyRole.Head);
        Assert.Equal(ParentKind.Guardian,
            Assert.Single(Lineage.Parents(store, ward).Value).Kind);
    }

    [Fact]
    public void TransferOnDeath_IneligibleDesignationFallsBackToDescendant()
    {
        var (store, family, head) = FamilyWithHead();
        var designated = AddMember(store, family, "Designated", BornAt);
        var child = AddMember(store, family, "Child", new SimulationInstant(10));
        Assert.True(Lineage.AddParent(
            store, child, head, ParentKind.Biological).IsSuccess);
        Assert.True(Succession.Designate(
            store, family, designated, BornAt).IsSuccess);
        Kill(store, designated, new SimulationInstant(5));
        Kill(store, head, new SimulationInstant(10));
        var dispatcher = new DomainEventDispatcher();
        var vacancies = 0;
        using var subscription = dispatcher.Subscribe<FamilyHeadVacant>(
            "test", 0, _ => vacancies++);

        var result = Succession.TransferOnDeath(
            store, head, new SimulationInstant(10), dispatcher, SessionId.New());

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertRole(store, child, FamilyRole.Head);
        AssertRole(store, designated, FamilyRole.Member);
        Assert.Null(Succession.Designation(store, family).Value);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.Equal(0, vacancies);
    }

    [Fact]
    public void TransferOnDeath_SkipsIneligibleChildAndFindsEligibleGrandchild()
    {
        var (store, family, head) = FamilyWithHead();
        var child = AddMember(store, family, "Child", new SimulationInstant(10));
        var grandchild = AddMember(store, family, "Grandchild", new SimulationInstant(20));
        Assert.True(Lineage.AddParent(
            store, child, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, grandchild, child, ParentKind.Adoptive).IsSuccess);
        Kill(store, child, new SimulationInstant(15));
        Kill(store, head, new SimulationInstant(30));

        var result = Succession.TransferOnDeath(
            store, head, new SimulationInstant(30));

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertRole(store, grandchild, FamilyRole.Head);
        AssertRole(store, child, FamilyRole.Member);
    }

    [Fact]
    public void TransferOnDeath_RepeatsTheRuleAtEachGeneration()
    {
        var (store, family, head) = FamilyWithHead();
        var child = AddMember(store, family, "Child", new SimulationInstant(10));
        var grandchild = AddMember(store, family, "Grandchild", new SimulationInstant(20));
        Assert.True(Lineage.AddParent(
            store, child, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, grandchild, child, ParentKind.Adoptive).IsSuccess);
        Kill(store, head, new SimulationInstant(30));

        Assert.True(Succession.TransferOnDeath(
            store, head, new SimulationInstant(30)).IsSuccess);
        AssertRole(store, child, FamilyRole.Head);

        Kill(store, child, new SimulationInstant(40));
        Assert.True(Succession.TransferOnDeath(
            store, child, new SimulationInstant(40)).IsSuccess);

        AssertRole(store, head, FamilyRole.Member);
        AssertRole(store, child, FamilyRole.Member);
        AssertRole(store, grandchild, FamilyRole.Head);
        Assert.Equal(1, History.Entries(store, grandchild).Value.Count(
            entry => entry.Kind == Succession.HeadChangedKind));
    }

    [Fact]
    public void TransferOnDeath_NoEligibleDescendantLeavesVacancy()
    {
        var (store, family, head) = FamilyWithHead();
        var deadChild = AddMember(store, family, "Dead child", new SimulationInstant(10));
        var ward = AddMember(store, family, "Ward", new SimulationInstant(5),
            FamilyRole.Guardian);
        Assert.True(Lineage.AddParent(
            store, deadChild, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            store, ward, head, ParentKind.Guardian).IsSuccess);
        Kill(store, deadChild, new SimulationInstant(15));
        Kill(store, head, new SimulationInstant(20));

        var result = Succession.TransferOnDeath(
            store, head, new SimulationInstant(20));

        Assert.True(result.IsSuccess, result.Error?.Message);
        AssertRole(store, head, FamilyRole.Member);
        AssertRole(store, deadChild, FamilyRole.Member);
        AssertRole(store, ward, FamilyRole.Guardian);
        Assert.Contains(History.Entries(store, head).Value,
            entry => entry.Kind == Succession.HeadVacantKind);
    }

    private static (EntityStore Store, EntityId Family, EntityId Head) FamilyWithHead()
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head", BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        return (store, family, head);
    }

    private static EntityId AddMember(
        EntityStore store,
        EntityId family,
        string name,
        SimulationInstant bornAt,
        FamilyRole role = FamilyRole.Member)
    {
        var character = CharacterFactory.Create(store, name, bornAt).Value;
        Assert.True(Families.Join(store, character, family, role).IsSuccess);
        return character;
    }

    private static void Kill(
        EntityStore store, EntityId character, SimulationInstant at)
    {
        Assert.True(History.Add(store, character, at,
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(store.Set(character, new VitalAttributes(0)).IsSuccess);
    }

    private static void AssertRole(
        EntityStore store, EntityId character, FamilyRole role)
        => Assert.Equal(role, Families.Membership(store, character).Value.Role);
}
