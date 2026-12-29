using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Explicit designation of the heir of one family. The component belongs to
/// the family entity; authority itself remains in each member's
/// <see cref="FamilyMembership"/> role.
/// </summary>
public sealed record FamilySuccession(
    EntityId Heir,
    SimulationInstant DesignatedAt) : IEntityComponent;
