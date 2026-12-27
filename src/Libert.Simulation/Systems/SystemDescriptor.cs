using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Simulation.Systems;

/// <summary>
/// Immutable scheduling metadata.
/// Runtime-time budgets are deliberately not represented until their measurement and
/// enforcement semantics are validated by profiling.
/// </summary>
public sealed class SystemDescriptor
{
    private readonly IReadOnlyList<ContentId> _dependencies;

    public ContentId Id { get; }
    public int ContractVersion { get; }
    public SimulationPhase Phase { get; }
    public SystemPriority Priority { get; }

    /// <summary>
    /// Planned simulated time between two runs, or zero to run on every tick.
    /// A run starts at the first tick that reaches its planned instant.
    /// </summary>
    public SimulationDuration Interval { get; }

    public bool IsCritical { get; }

    /// <summary>
    /// Allows a legacy capture to omit this stateless system. Its state must live
    /// in components owned by another system, so it can start from the restored store.
    /// </summary>
    public bool AllowMissingFromLegacyCapture { get; }
    public IReadOnlyList<ContentId> Dependencies => _dependencies;

    public SystemDescriptor(
        ContentId id,
        int contractVersion,
        SimulationPhase phase,
        SystemPriority priority,
        SimulationDuration interval,
        IEnumerable<ContentId>? dependencies = null,
        bool isCritical = false,
        bool allowMissingFromLegacyCapture = false)
    {
        if (string.IsNullOrWhiteSpace(id.Value))
            throw new ArgumentException("A valid system content ID is required.", nameof(id));
        if (contractVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(contractVersion));
        if (!Enum.IsDefined(phase))
            throw new ArgumentOutOfRangeException(nameof(phase));
        if (!Enum.IsDefined(priority))
            throw new ArgumentOutOfRangeException(nameof(priority));
        if (interval.IsNegative)
            throw new ArgumentOutOfRangeException(nameof(interval));

        var dependencyArray = dependencies?.ToArray() ?? [];
        if (dependencyArray.Any(dependency => string.IsNullOrWhiteSpace(dependency.Value)))
            throw new ArgumentException("Dependencies must contain valid content IDs.", nameof(dependencies));
        if (dependencyArray.Distinct().Count() != dependencyArray.Length)
            throw new ArgumentException("Dependencies cannot contain duplicates.", nameof(dependencies));
        if (dependencyArray.Contains(id))
            throw new ArgumentException("A system cannot depend on itself.", nameof(dependencies));

        Id = id;
        ContractVersion = contractVersion;
        Phase = phase;
        Priority = priority;
        Interval = interval;
        IsCritical = isCritical;
        AllowMissingFromLegacyCapture = allowMissingFromLegacyCapture;
        _dependencies = Array.AsReadOnly(dependencyArray);
    }
}
