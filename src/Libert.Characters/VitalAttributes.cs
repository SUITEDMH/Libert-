using Libert.Core.Entities;

namespace Libert.Characters;

/// <summary>
/// Base vitality of a character. Health lives between 0 (dead or dying) and
/// <see cref="MaxHealth"/>. Characters owns it: creation sets it, the
/// Characters codec serializes it, and during simulation only the needs
/// coupling system of Libert.AI (<c>ai.health</c>) changes it.
/// </summary>
public readonly record struct VitalAttributes(int Health) : IEntityComponent
{
    public const int MaxHealth = 100;
}
