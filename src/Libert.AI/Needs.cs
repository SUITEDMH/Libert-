using Libert.Core.Entities;

namespace Libert.AI;

/// <summary>
/// Physiological needs of one character: hunger climbs from 0 to
/// <see cref="MaxValue"/>, energy sinks from <see cref="MaxValue"/> to 0.
/// Owned by the AI module (ARCH-001 §4); only the needs system changes it
/// during simulation, and only the module's codec serializes it.
/// </summary>
public readonly record struct Needs(int Hunger, int Energy) : IEntityComponent
{
    public const int MaxValue = 100;

    /// <summary>A character just fed and rested.</summary>
    public static Needs Fresh => new(Hunger: 0, Energy: MaxValue);
}
