using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// One family alliance stored on a family entity. The link is semantically
/// mutual; its storage side only records which family formed it.
/// </summary>
public readonly record struct FamilyAllianceLink(
    EntityId OtherFamily,
    SimulationInstant FormedAt);
