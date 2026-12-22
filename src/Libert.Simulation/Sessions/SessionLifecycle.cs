namespace Libert.Simulation.Sessions;

/// <summary>Centralizes the legal transitions of a simulation session.</summary>
public static class SessionLifecycle
{
    public static bool CanTransition(SessionState current, SessionState next)
        => (current, next) switch
        {
            (SessionState.Created, SessionState.Initializing) => true,
            (SessionState.Initializing, SessionState.Running or SessionState.Faulted) => true,
            (SessionState.Running, SessionState.Paused or SessionState.Stopping or SessionState.Faulted) => true,
            (SessionState.Paused, SessionState.Running or SessionState.Stopping or SessionState.Faulted) => true,
            (SessionState.Stopping, SessionState.Stopped or SessionState.Faulted) => true,
            (SessionState.Faulted, SessionState.Stopping) => true,
            _ => false
        };

    public static SessionState Transition(SessionState current, SessionState next)
        => CanTransition(current, next)
            ? next
            : throw new InvalidOperationException(
                $"Invalid session lifecycle transition: {current} -> {next}.");
}
