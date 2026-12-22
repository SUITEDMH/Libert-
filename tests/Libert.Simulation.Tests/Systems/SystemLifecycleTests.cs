using Libert.Simulation.Systems;

namespace Libert.Simulation.Tests.Systems;

public sealed class SystemLifecycleTests
{
    [Theory]
    [InlineData(SystemLifecycleState.Registered, SystemLifecycleState.Initializing, true)]
    [InlineData(SystemLifecycleState.Initializing, SystemLifecycleState.Active, true)]
    [InlineData(SystemLifecycleState.Active, SystemLifecycleState.Faulted, true)]
    [InlineData(SystemLifecycleState.Stopped, SystemLifecycleState.Active, false)]
    [InlineData(SystemLifecycleState.Registered, SystemLifecycleState.Stopped, false)]
    public void CanTransition_ReportsAllowedTransitions(
        SystemLifecycleState current,
        SystemLifecycleState next,
        bool expected)
        => Assert.Equal(expected, SystemLifecycle.CanTransition(current, next));

    [Fact]
    public void Transition_RejectsInvalidTransition()
        => Assert.Throws<InvalidOperationException>(() =>
            SystemLifecycle.Transition(SystemLifecycleState.Stopped, SystemLifecycleState.Active));
}
