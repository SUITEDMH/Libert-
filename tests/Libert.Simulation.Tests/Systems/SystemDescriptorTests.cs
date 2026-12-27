using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Systems;

public sealed class SystemDescriptorTests
{
    [Fact]
    public void Constructor_StoresMetadataAndDependencies()
    {
        var dependency = ContentId.Parse("world.clock");
        var descriptor = new SystemDescriptor(
            ContentId.Parse("world.weather"), 1, SimulationPhase.ScheduledSystems,
            SystemPriority.High, new SimulationDuration(5), [dependency], true);

        Assert.Equal("world.weather", descriptor.Id.Value);
        Assert.Equal(1, descriptor.ContractVersion);
        Assert.Equal(SystemPriority.High, descriptor.Priority);
        Assert.Equal(5, descriptor.Interval.Ticks);
        Assert.Equal([dependency], descriptor.Dependencies);
        Assert.True(descriptor.IsCritical);
        Assert.False(descriptor.AllowMissingFromLegacyCapture);
    }

    [Fact]
    public void PhasesAndPriorities_KeepTheOrderOfTheContract()
    {
        Assert.Equal(
            ["CommandCollection", "CriticalSystems", "ScheduledSystems", "InteractionResolution",
                "EventPublication", "PersistenceMarking", "PresentationSummary"],
            Enum.GetNames<SimulationPhase>());
        Assert.Equal(
            ["Critical", "High", "Normal", "Low"],
            Enum.GetNames<SystemPriority>());
    }

    [Fact]
    public void Constructor_RejectsInvalidMetadata()
    {
        var id = ContentId.Parse("world.weather");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SystemDescriptor(id, 0, SimulationPhase.ScheduledSystems, SystemPriority.Normal, SimulationDuration.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, SystemPriority.Normal, new SimulationDuration(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SystemDescriptor(id, 1, (SimulationPhase)7, SystemPriority.Normal, SimulationDuration.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, (SystemPriority)4, SimulationDuration.Zero));
        Assert.Throws<ArgumentException>(() =>
            new SystemDescriptor(default, 1, SimulationPhase.ScheduledSystems, SystemPriority.Normal, SimulationDuration.Zero));
        Assert.Throws<ArgumentException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, SystemPriority.Normal, SimulationDuration.Zero, [default]));
    }

    [Fact]
    public void Constructor_RejectsDuplicateAndSelfDependencies()
    {
        var id = ContentId.Parse("world.weather");
        var dependency = ContentId.Parse("world.clock");

        Assert.Throws<ArgumentException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, SystemPriority.Normal, SimulationDuration.Zero, [dependency, dependency]));
        Assert.Throws<ArgumentException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, SystemPriority.Normal, SimulationDuration.Zero, [id]));
    }

    [Fact]
    public void Dependencies_AreCopied()
    {
        var dependencies = new List<ContentId> { ContentId.Parse("world.clock") };
        var descriptor = new SystemDescriptor(
            ContentId.Parse("world.weather"), 1, SimulationPhase.ScheduledSystems, SystemPriority.Normal,
            SimulationDuration.Zero, dependencies);

        dependencies.Clear();

        Assert.Single(descriptor.Dependencies);
    }
}
