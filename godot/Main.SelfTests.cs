using Godot;
using Libert.AI;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Messaging;
using Libert.Core.Results;
using Libert.Core.Time;
using Libert.Economy;
using Libert.Simulation.Entities;
using Libert.Simulation.Randomness;
using Libert.Simulation.Scheduling;
using Libert.Simulation.Sessions;
using Libert.Simulation.Systems;
using Libert.World;

namespace Libert.Host;

// The self-tests the host runs on start-up and on key press. They assert on the
// engine, not on the view, and write what they measured to the log.
public partial class Main
{
    /// <summary>Headless proof for --appearance-test: dump the features,
    /// cycle the outfit twice, then open the room so the cube color has to
    /// follow the same component.</summary>
    private void RunAppearanceTest()
    {
        var before = FeaturesLine();
        DumpFeatures("avant");
        CycleOutfit();
        CycleOutfit();
        var after = FeaturesLine();
        DumpFeatures("après deux changements");

        _hooks.Check(before.Length > 0 && after.Length > 0,
            "la tenue du joueur doit avoir des caractéristiques lisibles");
        _hooks.Check(before != after,
            "deux changements de tenue doivent changer les caractéristiques");

        TryEnterRoom();
        _hooks.Check(_room is not null, "la salle 3D doit s'ouvrir depuis le camp");
        Log($"apparence : {_hooks.Summary()}");
        GetTree().Quit(_hooks.Passed ? 0 : 1);
    }

    /// <summary>The appearance features as one comparable line, for the hook above.</summary>
    private string FeaturesLine()
    {
        if (_store is null)
            return string.Empty;
        var features = Appearances.FeaturesOf(_store, _habitant);
        if (features.IsFailure)
            return string.Empty;
        return string.Join(", ",
            features.Value.Select(feature => $"{feature.Feature.Value}={feature.Value}"));
    }
    /// <summary>Logs every recorded appearance feature of the player.</summary>
    private void DumpFeatures(string moment)
    {
        if (_store is null)
            return;
        var features = Appearances.FeaturesOf(_store, _habitant);
        if (features.IsFailure)
        {
            Log($"tenue ({moment}) illisible : {features.Error?.Code}");
            return;
        }

        var parts = new List<string>();
        foreach (var feature in features.Value)
            parts.Add($"{feature.Feature.Value}={feature.Value}");
        Log($"tenue ({moment}) : {(parts.Count > 0 ? string.Join(", ", parts) : "aucune")}");
    }
    /// <summary>Headless proof for --economy-test: assigns a catalog job,
    /// stocks a resource and trades some with the first NPC.</summary>
    private void RunEconomyTest(long tick)
    {
        if (_store is null || _habitant == default || _catalog is null)
            return;
        if (tick == _economyLastTick)
            return;
        _economyLastTick = tick;

        var fruit = ContentId.Parse(FruitEntryId);
        switch (tick)
        {
            case 1:
                Log("économie : début de la vérification");
                break;
            case 2:
            {
                var job = ContentId.Parse(GathererJobId);
                var entry = _catalog.Get(job);
                var assigned = entry.IsSuccess
                    && entry.Value.Category == ContentCategory.Job
                    && Jobs.Assign(_store, _habitant, job,
                            new SimulationInstant(
                                _session?.Clock.CurrentInstant.Ticks ?? 0))
                        .IsSuccess;
                var stocked = Stocks.Add(_store, _habitant, fruit, 3);
                Log($"économie : métier cueilleur assigné = {assigned},"
                    + $" stock fruit à3 = {stocked.IsSuccess}");
                _hooks.Check(assigned, "le métier cueilleur doit être assigné");
                _hooks.Check(stocked.IsSuccess, "le stock doit accepter trois fruits");
                break;
            }
            case 3:
            {
                if (_npcs.Count == 0)
                {
                    Log("économie : aucun PNJ pour l'échange");
                    _hooks.Check(false, "un PNJ doit être disponible pour l'échange");
                    break;
                }

                var npc = _npcs[0].Id;
                var given = Trades.Give(_store, _habitant, npc, fruit, 1);
                var mine = Stocks.Quantity(_store, _habitant, fruit).Value;
                var theirs = Stocks.Quantity(_store, npc, fruit).Value;
                Log($"économie : échange accepté = {given.IsSuccess},"
                    + $" joueur {mine}, pnj {theirs}");
                _hooks.Check(given.IsSuccess, "l'échange d'un fruit doit être accepté");
                _hooks.Check(mine == 2 && theirs == 1,
                    $"après l'échange, joueur 2 et pnj 1 (vu {mine} et {theirs})");
                break;
            }
            case 4:
                Log($"économie : {_hooks.Summary()}");
                GetTree().Quit(_hooks.Passed ? 0 : 1);
                break;
        }
    }
    /// <summary>Headless proof for --events-test: a real birth through
    /// the dispatcher, heard by the host subscriber.</summary>
    private void RunEventsTest(long tick)
    {
        if (_store is null || _habitant == default || _events is null)
            return;
        if (tick == _eventsLastTick)
            return;
        _eventsLastTick = tick;

        switch (tick)
        {
            case 1:
                Log("événements : début de la vérification");
                break;
            case 2:
            {
                var born = Births.Register(_store, "Pépite",
                    new SimulationInstant(
                        _session?.Clock.CurrentInstant.Ticks ?? 0),
                    events: _events,
                    sessionId: _session?.Id ?? SessionId.New());
                Log($"événements : naissance déclarée = {born.IsSuccess}");
                _hooks.Check(born.IsSuccess, "la naissance doit être enregistrée");
                break;
            }
            case 3:
                _hooks.Check(_heardBirth,
                    "l'abonné du journal doit avoir entendu la naissance");
                Log($"événements : {_hooks.Summary()}");
                GetTree().Quit(_hooks.Passed ? 0 : 1);
                break;
        }
    }
    /// <summary>Headless proof for --collision-test: logs each refused
    /// and accepted step with the resulting position.</summary>
    private void RunCollisionTest(long tick)
    {
        if (_store is null || _habitant == default)
            return;
        if (tick == _collisionLastTick)
            return;
        _collisionLastTick = tick;

        switch (tick)
        {
            case 1:
                Log("collision : début de la vérification");
                break;
            case 2:
            {
                var placed = _store.Set(_habitant,
                    new Location(new WorldPosition(89, 50)));
                if (placed.IsSuccess)
                    UpdatePlayerVisual();
                Log($"collision : départ (89, 50) posé = {placed.IsSuccess}");
                break;
            }
            case 3:
            {
                var entered = TryStepPlayer(new WorldPosition(90, 50));
                Log($"collision : étape dans l'eau acceptée = {entered},"
                    + $" position {PlayerPositionLine()}");
                _hooks.Check(!entered, "l'étape dans l'eau doit être refusée");
                break;
            }
            case 4:
            {
                var placed = _store.Set(_habitant,
                    new Location(new WorldPosition(31, 30)));
                if (placed.IsSuccess)
                    UpdatePlayerVisual();
                Log($"collision : départ (31, 30) posé = {placed.IsSuccess}");
                break;
            }
            case 5:
            {
                var onStone = TryStepPlayer(new WorldPosition(30, 30));
                Log($"collision : étape sur la pierre acceptée = {onStone},"
                    + $" position {PlayerPositionLine()}");
                _hooks.Check(!onStone, "l'étape sur la pierre doit être refusée");
                break;
            }
            case 6:
            {
                var open = TryStepPlayer(new WorldPosition(32, 30));
                Log($"collision : étape libre acceptée = {open},"
                    + $" position {PlayerPositionLine()}");
                _hooks.Check(open, "l'étape libre doit être acceptée");
                break;
            }
            case 7:
            {
                // A diagonal between two blocked cells. The water strip is too wide
                // for that: any diagonal into it also lands in it. The forest now
                // owns this part of the map, so both temporary rocks are explicit
                // children of it; their overlap with the ancestor forest is legal,
                // and their own single cells do not overlap each other.
                var forest = Zones.Named(_store!, "forêt");
                var rock = forest.IsSuccess
                    ? Zones.Create(_store!, "rocher_test",
                        new ZoneBounds(59, 60, 59, 60), forest.Value,
                        blocksMovement: true)
                    : default(Result<EntityId>);
                var secondRock = forest.IsSuccess
                    ? Zones.Create(_store!, "rocher_test_second",
                        new ZoneBounds(58, 61, 58, 61), forest.Value,
                        blocksMovement: true)
                    : default(Result<EntityId>);
                _hooks.Check(rock.IsSuccess && secondRock.IsSuccess,
                    "les deux rochers de la diagonale doivent être créés");
                var placed = _store!.Set(_habitant,
                    new Location(new WorldPosition(58, 60)));
                if (placed.IsSuccess)
                    UpdatePlayerVisual();
                var corner = TryStepPlayer(new WorldPosition(59, 61));
                Log($"collision : diagonale entre deux cases bloquées acceptée = {corner}"
                    + $" (attendu : faux), position {PlayerPositionLine()}");
                _hooks.Check(!corner, "la diagonale entre deux cases bloquées doit être refusée");
                if (rock.IsSuccess)
                    _store.Remove(rock.Value);
                if (secondRock.IsSuccess)
                    _store.Remove(secondRock.Value);
                Log($"collision : rochers de test retirés = {rock.IsSuccess && secondRock.IsSuccess}");
                break;
            }
            case 8:
            {
                // A slow frame: the movement asked for several cells at once must
                // take one, never jump over the water.
                var placed = _store.Set(_habitant,
                    new Location(new WorldPosition(88, 50)));
                if (placed.IsSuccess)
                    UpdatePlayerVisual();
                var jumped = TryStepPlayer(new WorldPosition(92, 50));
                Log($"collision : saut de quatre cases accepté = {jumped}"
                    + $" (attendu : faux), position {PlayerPositionLine()}");
                _hooks.Check(!jumped, "un pas de quatre cases doit être refusé");
                break;
            }
            case 9:
            {
                // And the one-cell walk towards the water stops at its edge.
                var walked = 0;
                for (var step = 0; step < 5; step++)
                {
                    var here = _store.Get<Location>(_habitant);
                    if (!here.IsSuccess)
                        break;
                    var next = Steps.OneStepTowards(
                        here.Value.Position, 100, here.Value.Position.Y);
                    if (TryStepPlayer(next))
                        walked++;
                    else
                        break;
                }

                Log($"collision : pas avant l'eau = {walked} (attendu : 1),"
                    + $" position {PlayerPositionLine()}");
                _hooks.Check(walked == 1, $"la marche doit s'arrêter au bord de l'eau ({walked} pas)");
                break;
            }
            case 10:
                Log($"collision : {_hooks.Summary()}");
                GetTree().Quit(_hooks.Passed ? 0 : 1);
                break;
        }
    }
    /// <summary>
    /// Headless proof for --sprite-test: the manifest is read, the avatar is
    /// built from the engine's appearance, then every direction and every
    /// column of the sheet is selected once. Textures decode on the CPU, so
    /// this runs without a GPU and without looking at the screen, which is
    /// the only way the sprite path can be checked in CI.
    /// </summary>
    private void RunSpriteTest()
    {
        if (_avatar is null)
        {
            Log("test sprites : aucun avatar construit, voir la ligne précédente");
            _hooks.Check(false, "l'avatar doit être construit depuis les sprites");
            Log($"sprites : {_hooks.Summary()}");
            GetTree().Quit(1);
            return;
        }

        var sprites = _sprites;
        Log($"test sprites : corps {_avatar.Body}, {_avatar.LayerCount} couches,"
            + $" {_avatar.ShadowCount} ombres,"
            + $" sprites dans {sprites?.SpriteRoot ?? "(racine inconnue)"}");

        for (var direction = 0; direction < WorkshopSpriteSet.Rows; direction++)
            _avatar.SetCell(direction, 1);
        for (var column = 0; column < WorkshopSpriteSet.Columns; column++)
            _avatar.SetCell(_direction, column);
        _avatar.Idle();

        Log($"test sprites : {WorkshopSpriteSet.Rows} directions et"
            + $" {WorkshopSpriteSet.Columns} colonnes parcourues sans erreur");
        _hooks.Check(_avatar.LayerCount > 0, "l'avatar doit avoir au moins une couche");
        _hooks.Check(_sprites is not null, "le jeu de sprites doit être chargé");
        _hooks.Check(WorkshopSpriteSet.Rows > 0 && WorkshopSpriteSet.Columns > 0,
            "le jeu de sprites doit annoncer ses directions et ses colonnes");
        Log($"sprites : {_hooks.Summary()}");
        GetTree().Quit(_hooks.Passed ? 0 : 1);
    }
}
