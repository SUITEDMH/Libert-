namespace Libert.Simulation.Systems;

public enum SystemLifecycleState : byte
{
    Registered = 0,
    WaitingForDependencies = 1,
    Initializing = 2,
    Active = 3,
    Disabled = 4,
    Faulted = 5,
    Stopping = 6,
    Stopped = 7
}

/// <summary>Centralizes the permitted lifecycle transitions.</summary>
public static class SystemLifecycle
{
    public static bool CanTransition(
        SystemLifecycleState current,
        SystemLifecycleState next)
        => (current, next) switch
        {
            (SystemLifecycleState.Registered, SystemLifecycleState.WaitingForDependencies or SystemLifecycleState.Initializing or SystemLifecycleState.Disabled) => true,
            (SystemLifecycleState.WaitingForDependencies, SystemLifecycleState.Initializing or SystemLifecycleState.Disabled or SystemLifecycleState.Faulted) => true,
            (SystemLifecycleState.Initializing, SystemLifecycleState.Active or SystemLifecycleState.Faulted or SystemLifecycleState.Stopping) => true,
            (SystemLifecycleState.Active, SystemLifecycleState.Disabled or SystemLifecycleState.Faulted or SystemLifecycleState.Stopping) => true,
            (SystemLifecycleState.Disabled, SystemLifecycleState.Initializing or SystemLifecycleState.Stopping or SystemLifecycleState.Stopped) => true,
            (SystemLifecycleState.Faulted, SystemLifecycleState.Stopping or SystemLifecycleState.Stopped) => true,
            (SystemLifecycleState.Stopping, SystemLifecycleState.Stopped or SystemLifecycleState.Faulted) => true,
            _ => false
        };

    public static SystemLifecycleState Transition(
        SystemLifecycleState current,
        SystemLifecycleState next)
        => CanTransition(current, next)
            ? next
            : throw new InvalidOperationException(
                $"Invalid system lifecycle transition: {current} -> {next}.");
}
