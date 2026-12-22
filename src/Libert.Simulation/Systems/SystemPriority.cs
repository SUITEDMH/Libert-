namespace Libert.Simulation.Systems;

/// <summary>
/// Order of the systems of one phase: the lowest value runs first.
/// The numbers are part of the contract (ARCH-003 §5.1).
/// </summary>
public enum SystemPriority : byte
{
    Critical = 0,
    High = 1,
    Normal = 2,
    Low = 3
}
