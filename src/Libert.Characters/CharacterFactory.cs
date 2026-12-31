using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// Creates characters in one validated step: an entity on the store, its
/// identity and its vital attributes. Store failures pass through unchanged so
/// the caller always sees the root cause.
/// </summary>
public static class CharacterFactory
{
    /// <summary>
    /// Adds a character to the store. The name is stored trimmed and must not
    /// be empty; health must be between 0 and <see cref="VitalAttributes.MaxHealth"/>.
    /// When <paramref name="isPlayer"/> is true, the persistent player marker is
    /// added in the same transactional creation.
    /// </summary>
    public static Result<EntityId> Create(
        EntityStore store,
        string name,
        SimulationInstant bornAt,
        int health = VitalAttributes.MaxHealth,
        ContentId? definitionId = null,
        int definitionVersion = 0,
        bool isPlayer = false)
    {
        ArgumentNullException.ThrowIfNull(store);

        if (string.IsNullOrWhiteSpace(name))
            return Failure("character.invalid_name",
                "A character needs a non-empty name.");
        if (bornAt.Ticks < 0)
            return Failure("character.invalid_birth",
                "The birth instant cannot be negative.");
        if (health is < 0 or > VitalAttributes.MaxHealth)
            return Failure("character.invalid_health",
                $"Health must be between 0 and {VitalAttributes.MaxHealth}.");

        var created = store.Create(definitionId, definitionVersion);
        if (created.IsFailure)
            return Result<EntityId>.Failure(created.Error!);

        var id = created.Value;
        var identity = store.Add(id, new CharacterIdentity(name.Trim(), bornAt));
        if (identity.IsFailure)
        {
            _ = store.Remove(id);
            return Result<EntityId>.Failure(identity.Error!);
        }

        var vitals = store.Add(id, new VitalAttributes(health));
        if (vitals.IsFailure)
        {
            _ = store.Remove(id);
            return Result<EntityId>.Failure(vitals.Error!);
        }

        if (isPlayer)
        {
            var player = store.Add(id, new PlayerCharacter());
            if (player.IsFailure)
            {
                _ = store.Remove(id);
                return Result<EntityId>.Failure(player.Error!);
            }
        }

        return Result<EntityId>.Success(id);
    }

    private static Result<EntityId> Failure(string code, string message)
        => Result<EntityId>.Failure(new Error(code, message, ErrorSeverity.Error));
}
