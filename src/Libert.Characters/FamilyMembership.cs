using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>
/// The family a character belongs to, with their role. One family per
/// character in the first version; leaving and joining another family is an
/// explicit replace.
/// </summary>
public readonly record struct FamilyMembership(
    EntityId Family, FamilyRole Role) : IEntityComponent;
