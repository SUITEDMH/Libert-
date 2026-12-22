namespace Libert.Simulation.Systems;

/// <summary>
/// Stable execution stages within one simulation tick.
/// The numbers are part of the contract (ARCH-003 §5.1).
/// </summary>
public enum SimulationPhase : byte
{
    CommandCollection = 0,
    CriticalSystems = 1,
    ScheduledSystems = 2,
    InteractionResolution = 3,
    EventPublication = 4,
    PersistenceMarking = 5,
    PresentationSummary = 6
}
