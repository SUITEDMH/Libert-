using Libert.Core.Identity;

namespace Libert.Characters;

/// <summary>
/// One directed link: how one character relates to another, with a kind and a
/// strength from 0 to <see cref="MaxStrength"/>. The target is a stable id,
/// never a nested reference (ARCH-001 §9).
/// </summary>
public readonly record struct RelationLink(
    EntityId Other, RelationKind Kind, int Strength)
{
    public const int MaxStrength = 100;
}
