using System.Reflection;
using Libert.Core.Time;
using Libert.Simulation.Sessions;
using Libert.Simulation.Time;

namespace Libert.Simulation.Tests.Time;

public sealed class SimulationClockTests
{
    [Fact]
    public void DefaultClock_UsesOneSecondFixedStepAndNormalSpeed()
    {
        var clock = new SimulationClock();

        Assert.Equal(TimeSpan.TicksPerSecond, clock.Step.Ticks);
        Assert.Equal(SimulationSpeed.Normal, clock.Speed);
        Assert.Equal(SimulationInstant.Zero, clock.CurrentInstant);
        Assert.Equal(SimulationDuration.Zero, clock.PendingDuration);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(1.0)]
    [InlineData(5.0)]
    [InlineData(20.0)]
    [InlineData(100.0)]
    public void Accumulate_AppliesConfiguredSpeed(double factor)
    {
        var speed = new SimulationSpeed((decimal)factor);
        var clock = new SimulationClock(initialSpeed: speed);

        clock.Accumulate(TimeSpan.FromSeconds(2));

        Assert.Equal((long)(TimeSpan.TicksPerSecond * 2m * (decimal)factor),
            clock.PendingDuration.Ticks);
    }

    [Fact]
    public void Accumulate_PreservesFractionalTicksAcrossCalls()
    {
        var clock = new SimulationClock(
            new SimulationDuration(10),
            SimulationSpeed.Quarter);

        clock.Accumulate(TimeSpan.FromTicks(1));
        clock.Accumulate(TimeSpan.FromTicks(1));
        clock.Accumulate(TimeSpan.FromTicks(1));

        Assert.Equal(0, clock.PendingDuration.Ticks);
        Assert.Equal(0.75m, clock.PendingFractionalTicks);

        clock.Accumulate(TimeSpan.FromTicks(1));

        Assert.Equal(1, clock.PendingDuration.Ticks);
        Assert.Equal(0m, clock.PendingFractionalTicks);
    }

    [Fact]
    public void SetSpeed_DoesNotRecalculatePreviouslyAccumulatedTime()
    {
        var clock = new SimulationClock(initialSpeed: SimulationSpeed.Normal);
        clock.Accumulate(TimeSpan.FromMilliseconds(500));

        clock.SetSpeed(SimulationSpeed.Fast);
        clock.Accumulate(TimeSpan.FromMilliseconds(100));

        Assert.Equal(TimeSpan.FromMilliseconds(1000).Ticks,
            clock.PendingDuration.Ticks);
    }

    [Fact]
    public void PausedSpeed_DoesNotAccumulateNewTime()
    {
        var clock = new SimulationClock(initialSpeed: SimulationSpeed.Paused);

        clock.Accumulate(TimeSpan.FromSeconds(30));

        Assert.Equal(SimulationDuration.Zero, clock.PendingDuration);
        Assert.False(clock.CanCompleteTick);
    }

    [Fact]
    public void TryCompleteTick_AdvancesInstantAndConsumesExactlyOneStep()
    {
        var clock = new SimulationClock(new SimulationDuration(10));
        clock.Accumulate(TimeSpan.FromTicks(25));

        var completed = clock.TryCompleteTick(out var instant);

        Assert.True(completed);
        Assert.Equal(10, instant.Ticks);
        Assert.Equal(instant, clock.CurrentInstant);
        Assert.Equal(15, clock.PendingDuration.Ticks);
        Assert.True(clock.CanCompleteTick);
    }

    [Fact]
    public void TryCompleteTick_WithoutFullStepDoesNotChangeClock()
    {
        var clock = new SimulationClock(new SimulationDuration(10));
        clock.Accumulate(TimeSpan.FromTicks(9));

        var completed = clock.TryCompleteTick(out var instant);

        Assert.False(completed);
        Assert.Equal(SimulationInstant.Zero, instant);
        Assert.Equal(SimulationInstant.Zero, clock.CurrentInstant);
        Assert.Equal(9, clock.PendingDuration.Ticks);
    }

    [Fact]
    public void TryCompleteTick_LeavesRemainingBacklogForLaterUpdates()
    {
        var clock = new SimulationClock(new SimulationDuration(10));
        clock.Accumulate(TimeSpan.FromTicks(35));

        Assert.True(clock.TryCompleteTick(out _));
        Assert.True(clock.TryCompleteTick(out _));

        Assert.Equal(20, clock.CurrentInstant.Ticks);
        Assert.Equal(15, clock.PendingDuration.Ticks);
    }

    [Fact]
    public void Accumulate_RejectsNegativeElapsedTime()
    {
        var clock = new SimulationClock();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => clock.Accumulate(TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public void Accumulate_RejectsPendingDurationOverflow()
    {
        var clock = new SimulationClock(initialSpeed: SimulationSpeed.Accelerated);

        Assert.Throws<OverflowException>(
            () => clock.Accumulate(TimeSpan.MaxValue));

        Assert.Equal(SimulationDuration.Zero, clock.PendingDuration);
    }

    [Fact]
    public void Accumulate_RejectsTimeBeyondRemainingSimulationTimeline()
    {
        var clock = new SimulationClock(
            new SimulationDuration(1),
            initialInstant: new SimulationInstant(long.MaxValue - 5));

        Assert.Throws<OverflowException>(
            () => clock.Accumulate(TimeSpan.FromTicks(6)));

        Assert.Equal(SimulationDuration.Zero, clock.PendingDuration);
        Assert.Equal(long.MaxValue - 5, clock.CurrentInstant.Ticks);
    }

    [Fact]
    public void PublicApi_OffersNoWayToAdvanceTimeOutsideASession()
    {
        var publicMethods = typeof(SimulationClock)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName);

        Assert.Empty(publicMethods);
        Assert.All(typeof(SimulationClock).GetProperties(),
            property => Assert.False(property.SetMethod?.IsPublic ?? false));
        Assert.False(typeof(SimulationLoop).IsPublic);
        Assert.DoesNotContain(typeof(SessionCoordinator).GetMethods(),
            method => method.Name == nameof(SessionCoordinator.ExecuteTick));
    }

    [Fact]
    public void CoreAndSimulation_DoNotReferencePersistenceOrGodot()
    {
        var assemblies = new[]
        {
            typeof(SimulationInstant).Assembly,
            typeof(SessionCoordinator).Assembly
        };

        foreach (var assembly in assemblies)
        {
            Assert.DoesNotContain(
                assembly.GetReferencedAssemblies(),
                reference => reference.Name is "GodotSharp"
                    or "Microsoft.Data.Sqlite"
                    or "Libert.Persistence"
                    or "Libert.Composition");
        }
    }

    [Fact]
    public void Constructor_RejectsNonPositiveFixedStep()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationClock(new SimulationDuration(0)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationClock(new SimulationDuration(-1)));
    }

    [Fact]
    public void Constructor_RejectsNegativeInitialInstant()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SimulationClock(initialInstant: new SimulationInstant(-1)));
    }
}
