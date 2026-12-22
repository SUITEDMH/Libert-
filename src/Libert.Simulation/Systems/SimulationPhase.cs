namespace Libert.Simulation.Systems;

/// <summary>Stable execution stages within one simulation tick.</summary>
public enum SimulationPhase : byte
{
    CollectCommands = 0,
    CriticalSystems = 1,
    ScheduledSystems = 2,
    ResolveInteractions = 3,
    PublishEvents = 4,
    PersistChanges = 5
}
