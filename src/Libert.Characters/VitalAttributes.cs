using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Base vitality of a character. Health lives between 0 (dead or dying) and
/// <see cref="MaxHealth"/>; the Characters module is the only one to change it.
/// </summary>
public readonly record struct VitalAttributes(int Health) : IEntityComponent
{
    public const int MaxHealth = 100;
}
