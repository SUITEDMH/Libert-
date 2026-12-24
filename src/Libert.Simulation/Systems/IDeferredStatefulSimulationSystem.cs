using Libert.Core.Results;

namespace Libert.Simulation.Systems;

/// <summary>
/// A stateful system whose encoding is too expensive to run while the session
/// lock is held (SES-022). The raw material is copied between two ticks, under
/// the lock, as a fast copy of immutable values; the encoding runs later, on a
/// background thread, before the save is written.
/// </summary>
public interface IDeferredStatefulSimulationSystem : IStatefulSimulationSystem
{
    /// <summary>
    /// Raw material of the state to keep, or null when there is nothing to keep.
    /// Called between two ticks while the session lock is held: it must copy
    /// values without encoding anything (no JSON, no codec).
    /// </summary>
    object? CaptureRawState();

    /// <summary>
    /// Encodes raw material into the JSON object kept in the save. Called off
    /// the session lock: it must read only the raw material, never live state.
    /// An unregistered codec or a bad document throws, which the scheduler
    /// turns into a refused save instead of a silent loss.
    /// </summary>
    string EncodeState(object raw);
}
