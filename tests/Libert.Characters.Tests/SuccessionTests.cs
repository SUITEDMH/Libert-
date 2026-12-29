using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class SuccessionTests
{
    private static readonly SimulationInstant BornAt = new(0);

    [Fact]
    public void Designate_AnNewbornMember_IsExplicitPersistedAndRecorded()
    {
        var (store, family, _, heir) = FamilyWithHead(heirBornAt: new SimulationInstant(10));
        var dispatcher = new DomainEventDispatcher();
        FamilyHeirDesignated? heard = null;
        using var subscription = dispatcher.Subscribe<FamilyHeirDesignated>(
            "test", 0, designated => heard = designated);
        var at = new SimulationInstant(10);

        var result = Succession.Designate(
            store, family, heir, at, dispatcher, SessionId.New());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(heir, result.Value.Heir);
        Assert.Equal(at, result.Value.DesignatedAt);
        Assert.Equal(heir, Succession.Designation(store, family).Value!.Heir);
        Assert.Null(heard);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal(family, heard!.Family);
        Assert.Equal(heir, heard.Heir);
        var fact = Assert.Single(History.Entries(store, heir).Value);
        Assert.Equal(Succession.HeirDesignatedKind, fact.Kind);
        Assert.Equal(at, fact.When);
    }

    [Fact]
    public void Designate_RefusesIneligibleHeirsWithoutChangingTheFamily()
    {
        var (store, family, head, heir) = FamilyWithHead();
        var outsider = CharacterFactory.Create(store, "Outsider", BornAt).Value;
        var unborn = CharacterFactory.Create(
            store, "Unborn", new SimulationInstant(100)).Value;
        Assert.True(Families.Join(store, unborn, family).IsSuccess);

        Assert.Equal("succession.not_member",
            Succession.Designate(store, family, outsider, BornAt).Error?.Code);
        Assert.Equal("succession.not_born",
            Succession.Designate(store, family, unborn,
                new SimulationInstant(50)).Error?.Code);
        Assert.Equal("succession.head_already",
            Succession.Designate(store, family, head, BornAt).Error?.Code);

        Assert.True(History.Add(store, heir, BornAt,
            CharacterLife.DeathKind).IsSuccess);
        Assert.Equal("succession.dead_heir",
            Succession.Designate(store, family, heir, BornAt).Error?.Code);
        Assert.Null(Succession.Designation(store, family).Value);
        Assert.Empty(History.Entries(store, heir).Value.Where(
            entry => entry.Kind == Succession.HeirDesignatedKind));
    }

    [Fact]
    public void TransferOnDeath_PromotesTheEligibleHeirAndConsumesTheDesignation()
    {
        var (store, family, head, heir) = FamilyWithHead();
        var at = new SimulationInstant(10);
        Assert.True(Succession.Designate(store, family, heir, at).IsSuccess);
        Assert.True(History.Add(store, head, at,
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(store.Set(head, new VitalAttributes(0)).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        FamilyHeadChanged? heard = null;
        using var subscription = dispatcher.Subscribe<FamilyHeadChanged>(
            "test", 0, changed => heard = changed);

        var result = Succession.TransferOnDeath(
            store, head, at, dispatcher, SessionId.New());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, heir).Value.Role);
        Assert.Null(Succession.Designation(store, family).Value);
        Assert.Null(heard);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal(head, heard!.PreviousHead);
        Assert.Equal(heir, heard.NewHead);
        Assert.Contains(History.Entries(store, head).Value,
            entry => entry.Kind == Succession.HeadChangedKind);
        Assert.Contains(History.Entries(store, heir).Value,
            entry => entry.Kind == Succession.HeadChangedKind);

        // The former head is now a Member: a repeated death pass is a no-op.
        var historyHead = History.Entries(store, head).Value.Length;
        var historyHeir = History.Entries(store, heir).Value.Length;
        Assert.True(Succession.TransferOnDeath(store, head, at).IsSuccess);
        Assert.Equal(historyHead, History.Entries(store, head).Value.Length);
        Assert.Equal(historyHeir, History.Entries(store, heir).Value.Length);
    }

    [Fact]
    public void TransferOnDeath_WithADeadHeir_LeavesTheFamilyVacant()
    {
        var (store, family, head, heir) = FamilyWithHead();
        Assert.True(Succession.Designate(store, family, heir, BornAt).IsSuccess);
        Assert.True(History.Add(store, heir, BornAt,
            CharacterLife.DeathKind).IsSuccess);
        var at = new SimulationInstant(10);
        Assert.True(History.Add(store, head, at,
            CharacterLife.DeathKind).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        FamilyHeadVacant? heard = null;
        using var subscription = dispatcher.Subscribe<FamilyHeadVacant>(
            "test", 0, vacant => heard = vacant);

        var result = Succession.TransferOnDeath(
            store, head, at, dispatcher, SessionId.New());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, heir).Value.Role);
        Assert.Null(Succession.Designation(store, family).Value);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal(family, heard!.Family);
        Assert.Equal(head, heard.PreviousHead);
        Assert.Contains(History.Entries(store, head).Value,
            entry => entry.Kind == Succession.HeadVacantKind);
    }

    [Fact]
    public void TransferOnDeath_WithoutADesignation_EmitsOneVacancy()
    {
        var (store, family, head, _) = FamilyWithHead();
        var at = new SimulationInstant(10);
        Assert.True(History.Add(store, head, at,
            CharacterLife.DeathKind).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        var vacancies = 0;
        using var subscription = dispatcher.Subscribe<FamilyHeadVacant>(
            "test", 0, _ => vacancies++);

        Assert.True(Succession.TransferOnDeath(
            store, head, at, dispatcher, SessionId.New()).IsSuccess);
        Assert.True(Succession.TransferOnDeath(
            store, head, at, dispatcher, SessionId.New()).IsSuccess);
        Assert.Empty(dispatcher.DispatchPending());

        Assert.Equal(1, vacancies);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(1, History.Entries(store, head).Value.Count(
            entry => entry.Kind == Succession.HeadVacantKind));
    }

    [Fact]
    public void TransferOnDeath_ANonHeadDeath_DoesNotTouchAuthority()
    {
        var (store, family, head, heir) = FamilyWithHead();
        Assert.True(Succession.Designate(store, family, heir, BornAt).IsSuccess);
        Assert.True(History.Add(store, heir, BornAt,
            CharacterLife.DeathKind).IsSuccess);

        Assert.True(Succession.TransferOnDeath(
            store, heir, new SimulationInstant(10)).IsSuccess);

        Assert.Equal(FamilyRole.Head,
            Families.Membership(store, head).Value.Role);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(store, heir).Value.Role);
        Assert.Equal(heir, Succession.Designation(store, family).Value!.Heir);
    }

    [Fact]
    public void Join_RefusesASecondHeadInTheSameFamily()
    {
        var (store, family, _, _) = FamilyWithHead();
        var other = CharacterFactory.Create(store, "Other", BornAt).Value;

        Assert.Equal("family.head_exists",
            Families.Join(store, other, family, FamilyRole.Head).Error?.Code);
        Assert.Equal("entity.component_missing",
            store.Get<FamilyMembership>(other).Error?.Code);
    }

    [Fact]
    public void FamilySuccessionCodec_RoundTripsAndRefusesInvalidValues()
    {
        var codec = new FamilySuccessionCodec();
        var value = new FamilySuccession(EntityId.New(), new SimulationInstant(123));

        var read = codec.Read(codec.Write(value));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(value, read.Value);
        Assert.Equal(ContentId.Parse("family.succession"), codec.Key);
        Assert.Equal("family.succession_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("family.succession_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("family.succession_invalid", codec.Read(
            "{\"heir\":\"" + Guid.Empty + "\",\"designatedAt\":0}").Error?.Code);
        Assert.Equal("family.succession_invalid", codec.Read(
            "{\"heir\":\"" + EntityId.New() + "\",\"designatedAt\":-1}").Error?.Code);
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new FamilySuccession(default, BornAt)));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new FamilySuccession(EntityId.New(), new SimulationInstant(-1))));
    }

    private static (EntityStore Store, EntityId Family, EntityId Head, EntityId Heir)
        FamilyWithHead(SimulationInstant? heirBornAt = null)
    {
        var store = new EntityStore();
        var head = CharacterFactory.Create(store, "Head", BornAt).Value;
        var heir = CharacterFactory.Create(
            store, "Heir", heirBornAt ?? BornAt).Value;
        var family = Families.Create(store, "Dawn").Value;
        Assert.True(Families.Join(store, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(store, heir, family).IsSuccess);
        return (store, family, head, heir);
    }
}
