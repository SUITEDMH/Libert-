using Libert.Core.Results;

namespace Libert.Simulation.Systems;

/// <summary>
/// Optional contract for a system whose state must survive a save and a restore.
/// A system that does not implement it keeps nothing: after a restore it starts
/// from its initial state, and its captured state must be null.
/// The state is a JSON fragment owned by the system; the scheduler only stores it
/// and hands it back. A system must raise the contract version of its descriptor
/// when the shape of that fragment changes, so that an incompatible state is
/// refused instead of being misread.
/// </summary>
public interface IStatefulSimulationSystem
{
    /// <summary>JSON object of the state to keep, or null when there is nothing to keep.</summary>
    string? CaptureState();

    /// <summary>
    /// Applies a state captured earlier. The argument is null when the system had
    /// nothing to keep at capture time. A failure refuses the whole restore.
    /// </summary>
    Result RestoreState(string? state);
}
