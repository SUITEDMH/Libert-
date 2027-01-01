using Libert.Characters;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;

namespace Libert.Content;

public enum ContentHabitKind : byte
{
    Eat = 0,
    Rest = 1,
    Wander = 2
}

/// <summary>Validated JSON definition of an NPC habit.</summary>
public sealed record ContentHabitDefinition(
    ContentId Id,
    int Version,
    ContentHabitKind Kind,
    long DurationTicks,
    int HungerDelta,
    int EnergyDelta,
    WorldPosition? Target,
    int Priority,
    ContentId? RelationTarget,
    RelationKind? RelationKind,
    int RelationWeight,
    ContentMetadata? Metadata)
{
    public static Result<ContentHabitDefinition> FromEntry(
        ContentEntry entry,
        int documentVersion,
        ContentCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(catalog);
        if (entry.Category != ContentCategory.Habit)
            return Failure("content.incompatible_content", $"'{entry.Id}' n'est pas une habitude.");
        var version = entry.Metadata?.Version ?? documentVersion;
        if (version < 1)
            return Failure("content.invalid_document", "La version d'une habitude doit être positive.");

        foreach (var key in entry.Parameters.Keys)
        {
            if (key is not ("label" or "kind" or "duration_ticks" or "hunger_delta"
                or "energy_delta" or "target_x" or "target_y" or "priority"
                or "relation_target" or "relation_kind" or "relation_weight"))
                return Failure("content.unsupported_habit",
                    $"Le paramètre '{key}' n'est pas pris en charge pour l'habitude '{entry.Id}'.");
        }

        if (!entry.Parameters.TryGetValue("kind", out var kindParameter)
            || kindParameter.Text is not { } rawKind)
            return Failure("content.missing_parameter", $"L'habitude '{entry.Id}' doit déclarer kind.");
        var kind = rawKind.Trim().ToLowerInvariant() switch
        {
            "eat" => ContentHabitKind.Eat,
            "rest" => ContentHabitKind.Rest,
            "wander" => ContentHabitKind.Wander,
            _ => (ContentHabitKind?)null
        };
        if (kind is not { } parsedKind)
            return Failure("content.unsupported_habit", $"Le kind '{rawKind}' est inconnu.");

        if (!TryInteger(entry, "duration_ticks", out var duration) || duration <= 0)
            return Failure("content.out_of_range", $"duration_ticks de '{entry.Id}' doit être un entier positif.");
        if (!TryInteger(entry, "hunger_delta", out var hunger, 0)
            || !TryInteger(entry, "energy_delta", out var energy, 0)
            || hunger is < -100 or > 100 || energy is < -100 or > 100)
            return Failure("content.out_of_range", $"Les effets de '{entry.Id}' doivent être entre -100 et 100.");
        if (!TryInteger(entry, "priority", out var priority, 0)
            || priority is < int.MinValue or > int.MaxValue)
            return Failure("content.out_of_range", $"priority de '{entry.Id}' doit être un entier.");

        WorldPosition? target = null;
        var hasX = entry.Parameters.ContainsKey("target_x");
        var hasY = entry.Parameters.ContainsKey("target_y");
        long x = 0;
        long y = 0;
        if (hasX != hasY || hasX && (!TryInteger(entry, "target_x", out x)
                || !TryInteger(entry, "target_y", out y)))
            return Failure("content.invalid_parameter", $"La cible de '{entry.Id}' doit avoir x et y entiers.");
        if (hasX)
            target = new WorldPosition(x, y);

        ContentId? relationTarget = null;
        if (entry.Parameters.TryGetValue("relation_target", out var relationParameter)
            && !relationParameter.IsNull)
        {
            if (relationParameter.Text is not { } rawTarget
                || !ContentId.TryParse(rawTarget, out var parsedTarget))
                return Failure("content.invalid_parameter", $"relation_target de '{entry.Id}' est invalide.");
            relationTarget = parsedTarget;
            if (!IsWorldCharacter(catalog, parsedTarget))
                return Failure("content.missing_reference",
                    $"L'habitude '{entry.Id}' référence un personnage absent : '{parsedTarget}'.");
        }

        RelationKind? relationKind = null;
        if (entry.Parameters.TryGetValue("relation_kind", out var kindRelation)
            && !kindRelation.IsNull)
        {
            if (kindRelation.Text is not { } rawRelation
                || !Enum.TryParse<RelationKind>(rawRelation, true, out var parsedRelation)
                || !Enum.IsDefined(parsedRelation))
                return Failure("content.unsupported_habit", $"relation_kind de '{entry.Id}' est inconnu.");
            relationKind = parsedRelation;
        }
        if (!TryInteger(entry, "relation_weight", out var relationWeight, 100)
            || relationWeight is < 0 or > 100)
            return Failure("content.out_of_range", $"relation_weight de '{entry.Id}' doit être entre 0 et 100.");
        if (relationTarget is null && (relationKind is not null || relationWeight != 100))
            return Failure("content.missing_parameter",
                $"Une relation sans relation_target ne peut pas activer de bonus.");

        return Result<ContentHabitDefinition>.Success(new ContentHabitDefinition(
            entry.Id, version, parsedKind, duration, (int)hunger, (int)energy,
            target, (int)priority, relationTarget, relationKind, (int)relationWeight,
            entry.Metadata));
    }

    private static bool IsWorldCharacter(ContentCatalog catalog, ContentId id)
    {
        var world = catalog.WorldContent;
        if (world is null)
            return false;
        foreach (var family in world.Families.IsDefaultOrEmpty
                     ? System.Collections.Immutable.ImmutableArray<WorldFamilyDefinition>.Empty
                     : world.Families)
        {
            foreach (var member in family.Members.IsDefaultOrEmpty
                         ? System.Collections.Immutable.ImmutableArray<WorldCharacterDefinition>.Empty
                         : family.Members)
                if (member.Id == id)
                    return true;
        }
        return false;
    }

    private static bool TryInteger(
        ContentEntry entry, string name, out long value, long defaultValue = 0)
    {
        value = defaultValue;
        if (!entry.Parameters.TryGetValue(name, out var parameter))
            return true;
        if (parameter.Number is not { } number || number != decimal.Truncate(number)
            || number < long.MinValue || number > long.MaxValue)
            return false;
        value = (long)number;
        return true;
    }

    private static Result<ContentHabitDefinition> Failure(string code, string message)
        => Result<ContentHabitDefinition>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
