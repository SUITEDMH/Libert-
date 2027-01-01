using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;

namespace Libert.AI;

/// <summary>Read-only relation bonuses used by canonical habit selection.</summary>
public static class NpcRelationBonus
{
    /// <summary>
    /// Calculates the maximum bonus of outgoing links matching a habit. The
    /// definition must resolve to exactly one runtime entity; ambiguous or
    /// missing targets deliberately produce no bonus.
    /// </summary>
    public static int Calculate(
        EntityStore store,
        EntityId from,
        NpcHabit habit)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (habit.RelationTarget is not { } targetDefinition)
            return 0;

        EntityId? resolved = null;
        foreach (var id in store.All())
        {
            var info = store.GetEntity(id);
            if (info.IsFailure || info.Value.DefinitionId != targetDefinition)
                continue;
            if (resolved is not null)
                return 0;
            resolved = id;
        }
        if (resolved is null)
            return 0;

        var relations = store.Get<SocialRelations>(from);
        if (relations.IsFailure)
            return 0;
        var bonus = 0;
        foreach (var link in relations.Value.Links.IsDefaultOrEmpty
                     ? System.Collections.Immutable.ImmutableArray<RelationLink>.Empty
                     : relations.Value.Links)
        {
            if (link.Other != resolved.Value
                || habit.RelationKind is { } kind && link.Kind != kind)
                continue;
            var candidate = (int)((long)link.Strength * habit.RelationWeight / 100);
            bonus = Math.Max(bonus, candidate);
        }
        return bonus;
    }

    /// <summary>Pure form useful for deterministic planners and tests.</summary>
    public static int Calculate(
        SocialRelations relations,
        EntityId target,
        NpcHabit habit,
        Func<EntityId, ContentId?> definitionOf)
    {
        ArgumentNullException.ThrowIfNull(relations);
        ArgumentNullException.ThrowIfNull(definitionOf);
        if (habit.RelationTarget is not { } targetDefinition
            || definitionOf(target) != targetDefinition)
            return 0;
        var bonus = 0;
        foreach (var link in relations.Links.IsDefaultOrEmpty
                     ? System.Collections.Immutable.ImmutableArray<RelationLink>.Empty
                     : relations.Links)
        {
            if (link.Other != target
                || habit.RelationKind is { } kind && link.Kind != kind)
                continue;
            bonus = Math.Max(bonus,
                (int)((long)link.Strength * habit.RelationWeight / 100));
        }
        return bonus;
    }
}
