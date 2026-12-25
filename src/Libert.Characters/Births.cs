using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>
/// One-step birth: the child gets its identity and vitality through the
/// factory, the parents are linked as biological filiation, and the birth
/// fact lands in the life history. Any refusal rolls the child back, so a
/// half-registered family never stays behind (ARCH-001 §9).
/// </summary>
public static class Births
{
    /// <summary>
    /// Registers a birth. The optional parents must exist and be
    /// characters; they are validated before the child is created so a
    /// bad link cannot leave an orphan entity behind. The birth fact is
    /// dated at the birth instant, which History allows.
    /// </summary>
    public static Result<EntityId> Register(
        EntityStore store,
        string name,
        SimulationInstant bornAt,
        EntityId? mother = null,
        EntityId? father = null,
        int health = VitalAttributes.MaxHealth,
        DomainEventDispatcher? events = null,
        SessionId? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        foreach (var parent in new[] { mother, father })
        {
            if (parent is not { } id)
                continue;
            if (!store.Contains(id))
                return Failure("entity.unknown",
                    $"Parent '{id}' does not exist.");
            if (store.Get<CharacterIdentity>(id).IsFailure)
                return Failure("birth.parent_not_a_character",
                    $"'{id}' is not a character and cannot be a parent.");
        }

        var child = CharacterFactory.Create(store, name, bornAt, health);
        if (child.IsFailure)
            return Result<EntityId>.Failure(child.Error!);

        foreach (var parent in new[] { mother, father })
        {
            if (parent is not { } id)
                continue;
            var link = Lineage.AddParent(store, child.Value, id,
                ParentKind.Biological);
            if (link.IsFailure)
            {
                _ = store.Remove(child.Value);
                return Result<EntityId>.Failure(link.Error!);
            }
        }

        var fact = History.Add(store, child.Value, bornAt,
            ContentId.Parse("character.birth"));
        if (fact.IsFailure)
        {
            _ = store.Remove(child.Value);
            return Result<EntityId>.Failure(fact.Error!);
        }

        events?.Publish(CharacterEvents.Born(
            child.Value, name.Trim(), bornAt, sessionId ?? SessionId.New()));

        return child;
    }

    private static Result<EntityId> Failure(string code, string message)
        => Result<EntityId>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
