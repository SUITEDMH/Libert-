using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// Taking over a world that came back from a save. Nothing is created here: the
/// entities are already in the store, and this only finds the ones the view needs
/// and draws them.
/// </summary>
/// <remarks>
/// The player is found by name, because the save does not say which entity is the
/// player (see <see cref="CharacterLookup"/>). Two characters sharing the name is a
/// refusal, not a guess: a resume that picks one of them silently would be a bug
/// nobody would see.
/// </remarks>
public partial class Main
{
    /// <summary>True once the world came from a save rather than from creation.</summary>
    private bool _restored;

    /// <summary>What the startup decided about the save it found, for the status text.</summary>
    private string _resumeSummary = "partie neuve";

    private string ResumeSummary => _resumeSummary;

    /// <summary>
    /// Finds the player, the camp and every drawn entity of the restored store, and
    /// draws what the view needs. Runs instead of the creation steps.
    /// </summary>
    private void AdoptRestoredWorld() => AdoptWorldViews(resumed: true);

    private void AdoptWorldViews(bool resumed)
    {
        var store = RequireStore();

        var player = CharacterLookup.PlayerOrLegacyName(
            store, PlayerName, out var usedLegacyName);
        if (player.IsFailure)
            throw new InvalidOperationException(
                $"Reprise impossible : identité du joueur introuvable ou ambiguë"
                + $" ({player.Error?.Code}). Relancez avec --new-game pour commencer"
                + " une partie neuve.");
        _habitant = player.Value;

        if (usedLegacyName)
        {
            // A legacy save has no player marker. The unique-name fallback is
            // explicit and is persisted now, so the next save no longer depends
            // on a display name. A missing or ambiguous name never gets here.
            var marked = store.Add(_habitant, new PlayerCharacter());
            if (marked.IsFailure)
                throw new InvalidOperationException(
                    $"Reprise impossible : migration de l'identité du joueur refusée"
                    + $" ({marked.Error?.Code}).");
            Log($"reprise : identité du joueur migrée depuis le nom legacy '{PlayerName}'");
        }

        var camp = FindCampZone(store);
        if (camp == default)
            throw new InvalidOperationException(
                "Reprise impossible : le camp n'est pas dans la sauvegarde. "
                + "Relancez avec --new-game pour commencer une partie neuve.");
        _campZone = camp;
        var bounds = store.Get<Zone>(_campZone);
        if (bounds.IsFailure)
            throw new InvalidOperationException(
                $"Reprise impossible : la zone du camp est illisible"
                + $" ({bounds.Error?.Code}). Relancez avec --new-game pour commencer"
                + " une partie neuve.");
        _campBounds = bounds.Value.Bounds;

        var climates = store.With<Climate>();
        if (climates.Length != 1)
            throw new InvalidOperationException(
                $"Reprise impossible : la sauvegarde doit contenir un climat unique"
                + $" ({climates.Length} trouvés). Relancez avec --new-game.");
        _climate = climates[0];

        DrawSocialNpcs(store);
        DrawRestoredStone(store);
        DrawRestoredBushes(store);

        Log(resumed
            ? $"reprise : {_npcs.Count} PNJ et la pierre retrouvés dans le store restauré"
            : $"monde : {_npcs.Count} PNJ et la pierre relus dans le store actif");
    }

    private EntityId FindCampZone(EntityStore store)
    {
        var definition = ContentId.Parse(CampZoneId);
        foreach (var id in store.With<Zone>())
        {
            var info = store.GetEntity(id);
            if (info.IsSuccess && info.Value.DefinitionId == definition)
                return id;
        }

        // Saves written before definition stamps still carry the stable display
        // name. They remain readable; new saves use the definition above.
        var legacy = Zones.Named(store, "camp");
        return legacy.IsSuccess ? legacy.Value : default;
    }

    private void DrawSocialNpcs(EntityStore store)
    {
        foreach (var id in store.With<CharacterIdentity>())
        {
            if (id == _habitant)
                continue;
            var location = store.Get<Location>(id);
            if (location.IsFailure)
                continue;
            AddNpcVisual(id, location.Value.Position);
        }
    }

    /// <summary>
    /// Every node of the ground the save still holds, drawn where it stands. A bush is
    /// only kept as an entity, so its square has to be rebuilt like the NPCs'.
    /// </summary>
    private void DrawRestoredBushes(EntityStore store)
    {
        foreach (var id in store.With<ResourceNode>())
        {
            var location = store.Get<Location>(id);
            if (location.IsFailure)
                continue;

            _bushes.Add(id);
            AddBushVisual(id, location.Value.Position);

            Log($"reprise : buisson retrouvé en ({location.Value.Position.X},"
                + $" {location.Value.Position.Y}) avec"
                + $" {Harvesting.Remaining(store, id)} unité(s)");
        }
    }

    private void DrawRestoredStone(EntityStore store)
    {
        foreach (var id in store.With<Location>())
        {
            var info = store.GetEntity(id);
            if (info.IsFailure || info.Value.DefinitionId?.Value != StoneId)
                continue;

            _stone = id;
            AddStoneVisual(store.Get<Location>(id).Value.Position);
            Log($"reprise : pierre du camp retrouvée en "
                + $"({store.Get<Location>(id).Value.Position.X}, "
                + $"{store.Get<Location>(id).Value.Position.Y})");
            return;
        }

        Log("reprise : aucune pierre dans la sauvegarde");
    }
}
