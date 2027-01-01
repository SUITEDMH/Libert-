using System.Collections.Immutable;
using Libert.AI;
using Libert.Characters;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.World;

namespace Libert.Composition;

/// <summary>Entity ids created from the stable ids of the social world block.</summary>
public sealed record MaterializedSocial(
    ImmutableDictionary<ContentId, EntityId> Families,
    ImmutableDictionary<ContentId, EntityId> Characters)
{
    public EntityId? PlayerFamily { get; init; }
}

/// <summary>
/// Materializes families and their characters through the same validated
/// character/family rules used by the rest of the engine. The whole operation
/// rolls back newly created entities when any step fails; existing world
/// geometry and the player are never removed.
/// </summary>
public static class SocialContentFactory
{
    public static Result<MaterializedSocial> Materialize(
        EntityStore store,
        WorldContentDefinitions? world,
        EntityId player,
        SimulationInstant bornAt,
        int definitionVersion = 1,
        long walkerSpeed = 1)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (definitionVersion < 1)
            return Failure("content.invalid_document",
                "Social definitions need a positive version.");
        if (bornAt.Ticks < 0)
            return Failure("character.invalid_birth",
                "The birth instant cannot be negative.");
        if (walkerSpeed <= 0 || walkerSpeed > Walker.MaxSpeedPerSecond)
            return Failure("content.out_of_range", "The walker speed is invalid.");

        var identity = store.Get<CharacterIdentity>(player);
        if (identity.IsFailure)
            return Result<MaterializedSocial>.Failure(identity.Error!);

        var familyDefinitions = world?.Families is { } declared
            && !declared.IsDefaultOrEmpty
            ? declared
            : ImmutableArray<WorldFamilyDefinition>.Empty;
        var playerFamilyId = world?.PlayerFamily;
        var playerRole = world?.PlayerRole;
        if (playerFamilyId is not null && playerRole is null
            || playerFamilyId is null && playerRole is not null)
            return Failure("content.invalid_document",
                "player_family and player_role must be declared together.");
        if (playerRole is { } role && !Enum.IsDefined(role))
            return Failure("content.invalid_parameter", "The player family role is invalid.");

        var socialIds = new HashSet<ContentId>();
        foreach (var family in familyDefinitions)
        {
            if (!ValidId(family.Id) || string.IsNullOrWhiteSpace(family.Name)
                || !socialIds.Add(family.Id))
                return Failure("content.duplicate_id", $"Invalid or duplicate family '{family.Id}'.");
            var members = MembersOf(family);
            if (members.Count(member => member.Role == FamilyRole.Head) > 1
                || members.Any(member => !Enum.IsDefined(member.Role)))
                return Failure("content.incompatible_content",
                    $"Family '{family.Id}' has invalid roles.");
            foreach (var member in members)
            {
                if (!ValidId(member.Id) || string.IsNullOrWhiteSpace(member.Name)
                    || !socialIds.Add(member.Id))
                    return Failure("content.duplicate_id",
                        $"Invalid or duplicate character '{member.Id}'.");
            }
        }

        foreach (var entityId in store.All())
        {
            var info = store.GetEntity(entityId);
            if (info.IsFailure)
                return Result<MaterializedSocial>.Failure(info.Error!);
            if (info.Value.DefinitionId is { } definitionId
                && socialIds.Contains(definitionId))
                return Failure("content.duplicate_id",
                    $"Social definition '{definitionId}' already has an entity.");
        }

        WorldFamilyDefinition? playerDefinition = null;
        if (playerFamilyId is { } familyId)
        {
            playerDefinition = familyDefinitions.FirstOrDefault(family => family.Id == familyId);
            if (playerDefinition is null)
                return Failure("content.missing_reference",
                    $"player_family references missing family '{familyId}'.");
            if (playerRole == FamilyRole.Head
                && MembersOf(playerDefinition).Any(member => member.Role == FamilyRole.Head))
                return Failure("family.head_exists",
                    $"Family '{familyId}' already has a head.");
            if (Families.Membership(store, player).IsSuccess)
                return Failure("family.exists",
                    $"Character '{player}' already belongs to a family.");
        }

        foreach (var family in familyDefinitions)
        {
            var members = MembersOf(family);
            foreach (var member in members)
            {
                var at = Zones.At(store, member.Position);
                if (at.IsFailure)
                    return Result<MaterializedSocial>.Failure(at.Error!);
                var blocked = Zones.IsBlocked(store, member.Position);
                if (blocked.IsFailure)
                    return Result<MaterializedSocial>.Failure(blocked.Error!);
                if (blocked.Value)
                    return Failure("content.incompatible_content",
                        $"Character '{member.Id}' starts in a blocked zone.");
            }
        }

        var families = new Dictionary<ContentId, EntityId>();
        var characters = new Dictionary<ContentId, EntityId>();
        var created = new List<EntityId>();
        var playerJoined = false;

        Result<MaterializedSocial> Fail(Error error)
        {
            if (playerJoined)
                _ = Families.Leave(store, player);
            for (var index = created.Count - 1; index >= 0; index--)
                _ = store.Remove(created[index]);
            return Result<MaterializedSocial>.Failure(error);
        }

        foreach (var family in familyDefinitions)
        {
            var familyEntity = Families.Create(
                store, family.Name, family.Id, definitionVersion);
            if (familyEntity.IsFailure)
                return Fail(familyEntity.Error!);
            created.Add(familyEntity.Value);
            families.Add(family.Id, familyEntity.Value);

            var members = MembersOf(family);
            foreach (var member in members)
            {
                var character = CharacterFactory.Create(
                    store, member.Name, bornAt,
                    definitionId: member.Id, definitionVersion: definitionVersion);
                if (character.IsFailure)
                    return Fail(character.Error!);
                created.Add(character.Value);
                characters.Add(member.Id, character.Value);

                var located = store.Set(character.Value, new Location(member.Position));
                if (located.IsFailure)
                    return Fail(located.Error!);
                if (member.Walker)
                {
                    var walking = store.Set(character.Value, new Walker(
                        member.Position, SpeedPerSecond: walkerSpeed, CarryUnitTicks: 0));
                    if (walking.IsFailure)
                        return Fail(walking.Error!);
                }

                var joined = Families.Join(store, character.Value, familyEntity.Value, member.Role);
                if (joined.IsFailure)
                    return Fail(joined.Error!);
            }
        }

        // Social NPCs opt into the canonical simulation here, at materialization.
        // Activation is idempotent and never touches the player character.
        foreach (var npc in characters.Values)
        {
            var activated = NpcObjectiveComposition.ActivateSocialNpc(store, npc);
            if (activated.IsFailure)
                return Fail(activated.Error!);
        }

        EntityId? playerFamily = null;
        if (playerDefinition is not { } definition)
            return Result<MaterializedSocial>.Success(new MaterializedSocial(
                families.ToImmutableDictionary(), characters.ToImmutableDictionary()));

        var joinedPlayer = Families.Join(
            store, player, families[definition.Id], playerRole!.Value);
        if (joinedPlayer.IsFailure)
            return Fail(joinedPlayer.Error!);
        playerJoined = true;
        playerFamily = families[definition.Id];

        return Result<MaterializedSocial>.Success(new MaterializedSocial(
            families.ToImmutableDictionary(), characters.ToImmutableDictionary())
        {
            PlayerFamily = playerFamily
        });
    }

    private static ImmutableArray<WorldCharacterDefinition> MembersOf(
        WorldFamilyDefinition family)
        => family.Members.IsDefaultOrEmpty
            ? ImmutableArray<WorldCharacterDefinition>.Empty
            : family.Members;

    private static bool ValidId(ContentId id)
        => ContentId.TryParse(id.Value, out _);

    private static Result<MaterializedSocial> Failure(string code, string message)
        => Result<MaterializedSocial>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
