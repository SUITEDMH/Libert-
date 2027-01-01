using Libert.Core.Identity;
using Libert.Core.Time;
using Libert.Simulation.Sessions;

namespace Libert.Composition;

/// <summary>Registration and legacy-capture rules for the activity runtime.</summary>
public static class ActivityRuntimeComposition
{
    public const string SystemId = "activities.runtime";

    /// <summary>Delay used by host requests: one simulated second.</summary>
    public static SimulationDuration DefaultDelay { get; } =
        new(TimeSpan.TicksPerSecond);

    private static readonly ContentId RuntimeSystemId = ContentId.Parse(SystemId);

    /// <summary>
    /// Fresh and current captures register the runtime. A marked capture that
    /// predates it stays unchanged; a legacy unmarked capture may start the
    /// stateless runtime with an empty restored queue.
    /// </summary>
    public static bool ShouldRegisterForCapture(SessionCapture? capture)
    {
        if (capture is null)
            return true;
        if (!capture.Systems.IsDefaultOrEmpty
            && capture.Systems.Any(entry => entry.SystemId == RuntimeSystemId))
            return true;
        return capture.ContentVersions is null;
    }
}
