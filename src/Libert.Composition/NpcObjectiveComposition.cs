using Libert.Core.Identity;
using Libert.Simulation.Sessions;

namespace Libert.Composition;

/// <summary>Composition rules for the optional NPC objective runtime.</summary>
public static class NpcObjectiveComposition
{
    private static readonly ContentId ObjectiveSystemId =
        ContentId.Parse("ai.npc_objectives");

    /// <summary>Decides whether a fresh or restored composition registers the
    /// objective system. A new or legacy composition may start it; a modern
    /// capture that predates it stays without the system instead of being
    /// silently upgraded.</summary>
    public static bool ShouldRegisterForCapture(SessionCapture? capture)
    {
        if (capture is null)
            return true;

        var hasObjectives = capture.Systems.Any(entry =>
            entry.SystemId == ObjectiveSystemId);
        return hasObjectives || capture.ContentVersions is null;
    }
}
