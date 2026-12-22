namespace Libert.Simulation.Sessions;

/// <summary>Lifecycle state of one simulation session.</summary>
public enum SessionState : byte
{
    Created = 0,
    Initializing = 1,
    Running = 2,
    Paused = 3,
    Stopping = 4,
    Stopped = 5,
    Faulted = 6
}
