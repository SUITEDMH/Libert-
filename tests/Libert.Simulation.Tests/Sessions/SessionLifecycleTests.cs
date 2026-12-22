using Libert.Simulation.Sessions;

namespace Libert.Simulation.Tests.Sessions;

public sealed class SessionLifecycleTests
{
    // Table of ARCH-005 §3.2. Everything else is forbidden.
    private static readonly HashSet<(SessionState From, SessionState To)> Allowed =
    [
        (SessionState.Created, SessionState.Initializing),
        (SessionState.Initializing, SessionState.Running),
        (SessionState.Initializing, SessionState.Faulted),
        (SessionState.Running, SessionState.Paused),
        (SessionState.Running, SessionState.Stopping),
        (SessionState.Running, SessionState.Faulted),
        (SessionState.Paused, SessionState.Running),
        (SessionState.Paused, SessionState.Stopping),
        (SessionState.Paused, SessionState.Faulted),
        (SessionState.Stopping, SessionState.Stopped),
        (SessionState.Stopping, SessionState.Faulted),
        (SessionState.Faulted, SessionState.Stopping)
    ];

    [Fact]
    public void Transitions_FollowTheTableOfTheSpecification()
    {
        foreach (var from in Enum.GetValues<SessionState>())
        {
            foreach (var to in Enum.GetValues<SessionState>())
            {
                var isAllowed = Allowed.Contains((from, to));

                Assert.True(isAllowed == SessionLifecycle.CanTransition(from, to), $"{from} -> {to}");
                if (isAllowed)
                    Assert.Equal(to, SessionLifecycle.Transition(from, to));
                else
                    Assert.Throws<InvalidOperationException>(() => SessionLifecycle.Transition(from, to));
            }
        }
    }
}
