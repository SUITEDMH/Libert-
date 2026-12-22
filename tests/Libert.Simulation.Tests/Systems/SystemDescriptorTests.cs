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
            10, new SimulationDuration(5), [dependency], true);

        Assert.Equal("world.weather", descriptor.Id.Value);
        Assert.Equal(1, descriptor.ContractVersion);
        Assert.Equal(10, descriptor.Priority);
        Assert.Equal(5, descriptor.MinimumInterval.Ticks);
        Assert.Equal([dependency], descriptor.Dependencies);
        Assert.True(descriptor.IsCritical);
    }

    [Fact]
    public void Constructor_RejectsInvalidMetadata()
    {
        var id = ContentId.Parse("world.weather");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SystemDescriptor(id, 0, SimulationPhase.ScheduledSystems, 0, SimulationDuration.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, 0, new SimulationDuration(-1)));
    }

    [Fact]
    public void Constructor_RejectsDuplicateAndSelfDependencies()
    {
        var id = ContentId.Parse("world.weather");
        var dependency = ContentId.Parse("world.clock");

        Assert.Throws<ArgumentException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, 0, SimulationDuration.Zero, [dependency, dependency]));
        Assert.Throws<ArgumentException>(() =>
            new SystemDescriptor(id, 1, SimulationPhase.ScheduledSystems, 0, SimulationDuration.Zero, [id]));
    }

    [Fact]
    public void Dependencies_AreCopied()
    {
        var dependencies = new List<ContentId> { ContentId.Parse("world.clock") };
        var descriptor = new SystemDescriptor(
            ContentId.Parse("world.weather"), 1, SimulationPhase.ScheduledSystems, 0,
            SimulationDuration.Zero, dependencies);

        dependencies.Clear();

        Assert.Single(descriptor.Dependencies);
    }
}
