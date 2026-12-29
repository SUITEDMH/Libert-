using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>One active conflict stored on a family entity.</summary>
public readonly record struct FamilyConflictLink(
    EntityId OtherFamily,
    FamilyConflictLevel Level,
    SimulationInstant DeclaredAt);
