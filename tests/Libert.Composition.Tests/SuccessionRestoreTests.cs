using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Entities;

namespace Libert.Composition.Tests;

public sealed class SuccessionRestoreTests
{
    [Fact]
    public void CaptureRestore_PreservesAutomaticSuccessionAcrossGenerations()
    {
        var codecs = SessionCodecs.Build();
        var source = new EntityStore();
        var head = CharacterFactory.Create(source, "Head",
            SimulationInstant.Zero).Value;
        var child = CharacterFactory.Create(source, "Child",
            new SimulationInstant(10)).Value;
        var grandchild = CharacterFactory.Create(source, "Grandchild",
            new SimulationInstant(20)).Value;
        var family = Families.Create(source, "Dawn").Value;
        Assert.True(Families.Join(source, head, family, FamilyRole.Head).IsSuccess);
        Assert.True(Families.Join(source, child, family).IsSuccess);
        Assert.True(Families.Join(source, grandchild, family).IsSuccess);
        Assert.True(Lineage.AddParent(
            source, child, head, ParentKind.Biological).IsSuccess);
        Assert.True(Lineage.AddParent(
            source, grandchild, child, ParentKind.Adoptive).IsSuccess);
        var firstDeath = new SimulationInstant(30);
        Assert.True(History.Add(source, head, firstDeath,
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(source.Set(head, new VitalAttributes(0)).IsSuccess);

        var captured = new EntityStoreSystem(source, codecs).CaptureState();
        Assert.NotNull(captured);
        var target = new EntityStore();
        var restored = new EntityStoreSystem(target, codecs);
        var restoreResult = restored.RestoreState(captured);
        Assert.True(restoreResult.IsSuccess, restoreResult.Error?.Message);

        Assert.True(Succession.TransferOnDeath(
            target, head, firstDeath).IsSuccess);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(target, child).Value.Role);

        var secondDeath = new SimulationInstant(40);
        Assert.True(History.Add(target, child, secondDeath,
            CharacterLife.DeathKind).IsSuccess);
        Assert.True(target.Set(child, new VitalAttributes(0)).IsSuccess);
        Assert.True(Succession.TransferOnDeath(
            target, child, secondDeath).IsSuccess);

        Assert.Equal(FamilyRole.Member,
            Families.Membership(target, head).Value.Role);
        Assert.Equal(FamilyRole.Member,
            Families.Membership(target, child).Value.Role);
        Assert.Equal(FamilyRole.Head,
            Families.Membership(target, grandchild).Value.Role);
        Assert.Equal(ParentKind.Adoptive,
            Assert.Single(Lineage.Parents(target, grandchild).Value).Kind);
    }
}
