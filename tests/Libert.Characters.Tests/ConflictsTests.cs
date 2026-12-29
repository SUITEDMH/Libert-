using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Time;

namespace Libert.Characters.Tests;

public sealed class ConflictsTests
{
    private static readonly SimulationInstant DeclaredAt = new(10);

    [Fact]
    public void Declare_CreatesASymmetricConflictAndQueuesTheEvent()
    {
        var (store, a, b, _) = ThreeFamilies();
        var dispatcher = new DomainEventDispatcher();
        FamilyConflictDeclared? heard = null;
        using var subscription = dispatcher.Subscribe<FamilyConflictDeclared>(
            "test", 0, declared => heard = declared);

        Assert.False(Conflicts.AreInConflict(store, a, b).Value);
        var result = Conflicts.Declare(
            store, a, b, DeclaredAt, dispatcher, SessionId.New());

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(Conflicts.AreInConflict(store, a, b).Value);
        Assert.True(Conflicts.AreInConflict(store, b, a).Value);
        Assert.Equal([b], Conflicts.ConflictPartners(store, a).Value.ToArray());
        Assert.Equal([a], Conflicts.ConflictPartners(store, b).Value.ToArray());
        var link = Assert.Single(store.Get<FamilyConflicts>(a).Value.Links);
        Assert.Equal(b, link.OtherFamily);
        Assert.Equal(FamilyConflictLevel.Dispute, link.Level);
        Assert.Equal(DeclaredAt, link.DeclaredAt);
        Assert.Null(heard);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.NotNull(heard);
        Assert.Equal(a, heard!.Family);
        Assert.Equal(b, heard.OtherFamily);
        Assert.Equal(FamilyConflictLevel.Dispute, heard.Level);
    }

    [Fact]
    public void Declare_SupportsSeveralConflictsInFamilyCreationOrder()
    {
        var (store, a, b, c) = ThreeFamilies();

        Assert.True(Conflicts.Declare(store, a, b, DeclaredAt).IsSuccess);
        Assert.True(Conflicts.Declare(store, a, c, DeclaredAt).IsSuccess);
        Assert.True(Conflicts.Declare(store, b, c, DeclaredAt).IsSuccess);

        Assert.Equal([b, c], Conflicts.ConflictPartners(store, a).Value.ToArray());
        Assert.Equal([a, c], Conflicts.ConflictPartners(store, b).Value.ToArray());
        Assert.Equal([a, b], Conflicts.ConflictPartners(store, c).Value.ToArray());
    }

    [Fact]
    public void Declare_RefusesInvalidDuplicateAndAlliedFamilies()
    {
        var (store, a, b, c) = ThreeFamilies();
        var bare = store.Create().Value;

        Assert.Equal("conflict.self",
            Conflicts.Declare(store, a, a, DeclaredAt).Error?.Code);
        Assert.Equal("entity.unknown",
            Conflicts.Declare(store, a, EntityId.New(), DeclaredAt).Error?.Code);
        Assert.Equal("family.not_a_family",
            Conflicts.Declare(store, a, bare, DeclaredAt).Error?.Code);
        Assert.Equal("conflict.invalid_instant",
            Conflicts.Declare(store, a, b, new SimulationInstant(-1)).Error?.Code);

        Assert.True(Alliances.Form(store, a, b, DeclaredAt).IsSuccess);
        Assert.Equal("conflict.allied",
            Conflicts.Declare(store, a, b, DeclaredAt).Error?.Code);
        Assert.True(Conflicts.Declare(store, a, c, DeclaredAt).IsSuccess);
        Assert.Equal("conflict.exists",
            Conflicts.Declare(store, a, c, DeclaredAt).Error?.Code);
        Assert.Equal("conflict.exists",
            Conflicts.Declare(store, c, a, DeclaredAt).Error?.Code);
        Assert.Single(store.Get<FamilyConflicts>(a).Value.Links);
    }

    [Fact]
    public void Escalate_WorksFromEitherSideAndStopsAtWar()
    {
        var (store, a, b, c) = ThreeFamilies();
        Assert.True(Conflicts.Declare(store, a, b, DeclaredAt).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        var changes = new List<(FamilyConflictLevel Previous, FamilyConflictLevel Next)>();
        using var subscription = dispatcher.Subscribe<FamilyConflictEscalated>(
            "test", 0, changed => changes.Add((changed.PreviousLevel, changed.Level)));

        Assert.True(Conflicts.Escalate(
            store, b, a, new SimulationInstant(20), dispatcher).IsSuccess);
        Assert.True(Conflicts.Escalate(
            store, a, b, new SimulationInstant(30), dispatcher).IsSuccess);
        var atWar = Conflicts.Escalate(
            store, a, b, new SimulationInstant(40), dispatcher);
        var missing = Conflicts.Escalate(
            store, a, c, new SimulationInstant(40), dispatcher);

        Assert.Equal("conflict.max_level", atWar.Error?.Code);
        Assert.Equal("conflict.missing", missing.Error?.Code);
        Assert.Equal(FamilyConflictLevel.War,
            Assert.Single(store.Get<FamilyConflicts>(a).Value.Links).Level);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.Equal(2, changes.Count);
        Assert.Equal((FamilyConflictLevel.Dispute, FamilyConflictLevel.Rivalry), changes[0]);
        Assert.Equal((FamilyConflictLevel.Rivalry, FamilyConflictLevel.War), changes[1]);
    }

    [Fact]
    public void Resolve_RemovesConflictAndAllowsRedeclaration()
    {
        var (store, a, b, _) = ThreeFamilies();
        Assert.True(Conflicts.Declare(store, a, b, DeclaredAt).IsSuccess);
        var dispatcher = new DomainEventDispatcher();
        var resolved = 0;
        using var subscription = dispatcher.Subscribe<FamilyConflictResolved>(
            "test", 0, _ => resolved++);
        var at = new SimulationInstant(20);

        Assert.True(Conflicts.Resolve(
            store, b, a, at, dispatcher, SessionId.New()).IsSuccess);
        var missing = Conflicts.Resolve(store, a, b, at, dispatcher);
        Assert.Equal("conflict.missing", missing.Error?.Code);
        Assert.Empty(dispatcher.DispatchPending());
        Assert.Equal(1, resolved);
        Assert.False(Conflicts.AreInConflict(store, a, b).Value);

        Assert.True(Conflicts.Declare(
            store, a, b, new SimulationInstant(30)).IsSuccess);
        Assert.Equal(FamilyConflictLevel.Dispute,
            Assert.Single(store.Get<FamilyConflicts>(a).Value.Links).Level);
    }

    [Fact]
    public void ConflictAndAlliance_AreMutuallyExclusiveInBothDirections()
    {
        var (store, a, b, _) = ThreeFamilies();
        Assert.True(Conflicts.Declare(store, a, b, DeclaredAt).IsSuccess);

        Assert.Equal("alliance.conflict",
            Alliances.Form(store, a, b, DeclaredAt).Error?.Code);
        Assert.True(Conflicts.Resolve(store, a, b, new SimulationInstant(20)).IsSuccess);
        Assert.True(Alliances.Form(store, a, b, new SimulationInstant(30)).IsSuccess);
        Assert.Equal("conflict.allied",
            Conflicts.Declare(store, b, a, new SimulationInstant(40)).Error?.Code);
    }

    [Fact]
    public void EscalateAndResolve_RefuseAmbiguousDuplicateStorage()
    {
        var (store, a, b, _) = ThreeFamilies();
        Assert.True(Conflicts.Declare(store, a, b, DeclaredAt).IsSuccess);
        Assert.True(store.Set(b, new FamilyConflicts(
        [
            new FamilyConflictLink(a, FamilyConflictLevel.Dispute, DeclaredAt),
        ])).IsSuccess);

        var escalated = Conflicts.Escalate(store, a, b, new SimulationInstant(20));
        var resolved = Conflicts.Resolve(store, a, b, new SimulationInstant(20));

        Assert.Equal("conflict.ambiguous", escalated.Error?.Code);
        Assert.Equal("conflict.ambiguous", resolved.Error?.Code);
        Assert.Equal(FamilyConflictLevel.Dispute,
            Assert.Single(store.Get<FamilyConflicts>(a).Value.Links).Level);
        Assert.Single(store.Get<FamilyConflicts>(b).Value.Links);
    }

    [Fact]
    public void FamilyConflictsCodec_RoundTripsAndRefusesInvalidValues()
    {
        var codec = new FamilyConflictsCodec();
        var otherA = EntityId.New();
        var otherB = EntityId.New();
        var value = new FamilyConflicts(
        [
            new FamilyConflictLink(otherA, FamilyConflictLevel.Dispute, DeclaredAt),
            new FamilyConflictLink(otherB, FamilyConflictLevel.War,
                new SimulationInstant(20)),
        ]);

        var read = codec.Read(codec.Write(value));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.Equal(value.Links.ToArray(), read.Value.Links.ToArray());
        Assert.Equal(ContentId.Parse("family.conflicts"), codec.Key);
        Assert.Equal("family.conflicts_invalid", codec.Read("not json").Error?.Code);
        Assert.Equal("family.conflicts_invalid", codec.Read("{}").Error?.Code);
        Assert.Equal("family.conflicts_invalid", codec.Read(
            "{\"conflicts\":[{\"other\":\"" + Guid.Empty + "\",\"level\":0,\"declaredAt\":0}]}")
            .Error?.Code);
        Assert.Equal("family.conflicts_invalid", codec.Read(
            "{\"conflicts\":[{\"other\":\"" + otherA + "\",\"level\":255,\"declaredAt\":0}]}")
            .Error?.Code);
        Assert.Equal("family.conflicts_invalid", codec.Read(
            "{\"conflicts\":[{\"other\":\"" + otherA + "\",\"level\":0,\"declaredAt\":-1}]}")
            .Error?.Code);
        Assert.Equal("family.conflicts_invalid", codec.Read(
            "{\"conflicts\":[" +
            "{\"other\":\"" + otherA + "\",\"level\":0,\"declaredAt\":0}," +
            "{\"other\":\"" + otherA + "\",\"level\":1,\"declaredAt\":1}]}")
            .Error?.Code);
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new FamilyConflicts(
            [new FamilyConflictLink(otherA, (FamilyConflictLevel)255, DeclaredAt)])));
        Assert.Throws<InvalidOperationException>(() => codec.Write(
            new FamilyConflicts(
            [
                new FamilyConflictLink(otherA, FamilyConflictLevel.Dispute, DeclaredAt),
                new FamilyConflictLink(otherA, FamilyConflictLevel.War, DeclaredAt),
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
