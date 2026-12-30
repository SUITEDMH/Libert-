using System.Collections.Immutable;
using System.Text.Json;
using Libert.Characters;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>Reads and validates the optional social block of a world document.</summary>
internal static partial class WorldContentLoader
{
    private static Error? ReadFamily(
        JsonElement element, out WorldFamilyDefinition? definition)
    {
        definition = null;
        if (EnsureObject(element, "id", "name", "members") is { } error)
            return error;
        if (ReadRequiredId(element, "id", out var id) is { } idError)
            return idError;
        if (ReadRequiredString(element, "name", out var name) is { } nameError)
            return nameError;
        if (!element.TryGetProperty("members", out var rawMembers))
            return MakeError("content.invalid_document", "A family needs members.");
        if (ReadArray(rawMembers, "members", true, out var memberElements) is { } membersError)
            return membersError;

        var members = ImmutableArray.CreateBuilder<WorldCharacterDefinition>();
        foreach (var memberElement in memberElements)
        {
            if (ReadCharacter(memberElement, out var member) is { } memberError)
                return memberError;
            members.Add(member!);
        }

        definition = new WorldFamilyDefinition(id, name.Trim(), members.ToImmutable());
        return null;
    }

    private static Error? ReadCharacter(
        JsonElement element, out WorldCharacterDefinition? definition)
    {
        definition = null;
        if (EnsureObject(element, "id", "name", "role", "position", "walker") is { } error)
            return error;
        if (ReadRequiredId(element, "id", out var id) is { } idError)
            return idError;
        if (ReadRequiredString(element, "name", out var name) is { } nameError)
            return nameError;
        if (!element.TryGetProperty("role", out var rawRole)
            || rawRole.ValueKind != JsonValueKind.String
            || !Enum.TryParse<FamilyRole>(rawRole.GetString(), true, out var role)
            || !Enum.IsDefined(role))
            return MakeError("content.invalid_parameter", "A character role is invalid.");
        if (!element.TryGetProperty("position", out var rawPosition))
            return MakeError("content.invalid_document", "A character needs a position.");
        if (ReadPosition(rawPosition, out var position) is { } positionError)
            return positionError;
        if (!element.TryGetProperty("walker", out var rawWalker)
            || rawWalker.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return MakeError("content.invalid_parameter", "A character walker flag must be boolean.");

        definition = new WorldCharacterDefinition(
            id, name.Trim(), role, position, rawWalker.GetBoolean());
        return null;
    }

    private static Error? ReadOptionalFamilyRole(
        JsonElement raw, string field, out FamilyRole? role)
    {
        role = null;
        if (!raw.TryGetProperty(field, out var value)
            || value.ValueKind == JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.String
            && Enum.TryParse<FamilyRole>(value.GetString(), true, out var parsed)
            && Enum.IsDefined(parsed))
        {
            role = parsed;
            return null;
        }
        return MakeError("content.invalid_parameter", $"'{field}' is invalid.");
    }

    private static Error? ValidateSocialReferences(
        IReadOnlyDictionary<ContentId, WorldFamilyDefinition> families,
        ContentId? playerFamily,
        FamilyRole? playerRole)
    {
        if (playerFamily is null && playerRole is not null
            || playerFamily is not null && playerRole is null)
            return MakeError("content.invalid_document",
                "player_family and player_role must be declared together.");

        foreach (var family in families.Values)
        {
            if (family.Members.Count(member => member.Role == FamilyRole.Head) > 1)
                return MakeError("content.incompatible_content",
                    $"Family '{family.Id}' declares more than one head.");
        }

        if (playerFamily is not { } familyId)
            return null;
        if (!families.TryGetValue(familyId, out var playerFamilyDefinition))
            return MakeError("content.missing_reference",
                $"player_family references missing family '{familyId}'.");
        if (playerRole == FamilyRole.Head
            && playerFamilyDefinition.Members.Any(member => member.Role == FamilyRole.Head))
            return MakeError("content.incompatible_content",
                $"Family '{familyId}' already has a head; the player cannot also be head.");
        return null;
    }

}
