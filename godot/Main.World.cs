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

// The stone, the inhabitants and the rooms: everything the player acts on
// besides himself.
public partial class Main
{
    /// <summary>
    /// The pickable stone of the first3D activity: a plain Location entity
    /// at (30, 30) in the camp, drawn as a square on the map. Creation
    /// failures stop the startup like every other world fixture.
    /// </summary>
    /// <summary>
    /// The stone's square, at the place the store says. Split from the creation so
    /// a resumed world draws the object it restored, wherever it was left.
    /// </summary>
    private void AddStoneVisual(WorldPosition position)
    {
        _stoneVisual = new ColorRect
        {
            Size = new Vector2(12, 12),
            Color = _stoneColor,
            MouseFilter = MouseFilterEnum.Ignore,
            Position = MapOrigin
                + new Vector2(position.X * PixelsPerUnit, position.Y * PixelsPerUnit)
                - new Vector2(6, 6)
        };
        AddChild(_stoneVisual);
    }

    private void SpawnStone()
    {
        if (_store is null)
            return;

        if (_catalog is null)
            throw new InvalidOperationException("Catalogue de contenus non chargé.");
        var stoneDefinition = ContentId.Parse(StoneId);
        var created = _store.Create(
            stoneDefinition, _catalog.DefinitionVersions[stoneDefinition]);
        if (!created.IsSuccess)
            throw new InvalidOperationException(
                $"Création de la pierre impossible : {created.Error?.Code} - {created.Error?.Message}");
        _stone = created.Value;
        var stoneInfo = _store.GetEntity(_stone);

        var placed = _store.Set(_stone, new Location(new WorldPosition(30, 30)));
        if (!placed.IsSuccess)
            throw new InvalidOperationException(
                $"Placement de la pierre impossible : {placed.Error?.Code} - {placed.Error?.Message}");

        AddStoneVisual(new WorldPosition(30, 30));
        Log($"objet du camp posé : {_stoneLabel} à (30, 30)"
            + $" (définition {stoneInfo.Value.DefinitionId}"
            + $" v{stoneInfo.Value.DefinitionVersion})");
    }
    /// <summary>The persistent carried state of the stone, read from the world
    /// store rather than kept as a second host-only boolean.</summary>
    private Result<bool> StoneCarriedResult
    {
        get
        {
            if (_store is null || _stone == default)
                return Result<bool>.Success(false);
            return StoneInteractions.IsCarriedBy(_store, _stone);
        }
    }

    private Result<bool> StoneCarriedByPlayerResult
    {
        get
        {
            if (_store is null || _stone == default)
                return Result<bool>.Success(false);
            return StoneInteractions.IsCarriedBy(_store, _stone, _habitant);
        }
    }

    private bool StoneCarried => StoneCarriedResult.IsSuccess && StoneCarriedResult.Value;
    private bool StoneCarriedByPlayer
        => StoneCarriedByPlayerResult.IsSuccess && StoneCarriedByPlayerResult.Value;

    /// <summary>
    /// Draws every resource node materialized by the active world document. The
    /// document owns identity, item, position and quantities; the host only mirrors
    /// those engine entities into the view.
    /// </summary>
    private void SpawnResourceNodes()
    {
        var store = RequireStore();
        if (_catalog is null)
            throw new InvalidOperationException("Catalogue de contenus non chargé.");

        foreach (var id in store.With<ResourceNode>())
        {
            var location = store.Get<Location>(id);
            var node = store.Get<ResourceNode>(id);
            if (location.IsFailure || node.IsFailure)
                throw new InvalidOperationException(
                    $"Gisement entité {id} illisible : "
                    + $"{location.Error?.Code ?? node.Error?.Code}");
            if (_bushes.Contains(id))
                continue;
            _bushes.Add(id);
            AddBushVisual(id, location.Value.Position);
            Log($"gisement posé à ({location.Value.Position.X}, {location.Value.Position.Y}) : "
                + $"{node.Value.Item} ×{node.Value.Quantity}, capacité {node.Value.FullCapacity}");
        }
        Log($"{_bushes.Count} gisement(s) materialisé(s) par le catalogue {_eraName}");
    }

    private void AddBushVisual(EntityId id, WorldPosition position)
    {
        var visual = new ColorRect
        {
            Size = NpcSquareSize,
            Color = ResourceColour(id),
            MouseFilter = MouseFilterEnum.Ignore,
            Position = MapOrigin
                + new Vector2(position.X * PixelsPerUnit, position.Y * PixelsPerUnit)
                - NpcSquareSize / 2
        };
        AddChild(visual);
        _bushVisuals[id] = visual;
    }

    private Color ResourceColour(EntityId id)
    {
        var fallback = new Color(0.35f, 0.6f, 0.25f, 1f);
        if (_store is null || _catalog is null)
            return fallback;
        var node = _store.Get<ResourceNode>(id);
        if (node.IsFailure)
            return fallback;
        var item = _catalog.Get(node.Value.Item);
        if (item.IsFailure)
            return fallback;
        var red = OptionalNumber(item.Value, "color_r");
        var green = OptionalNumber(item.Value, "color_g");
        var blue = OptionalNumber(item.Value, "color_b");
        return red is not null && green is not null && blue is not null
            ? new Color((float)red.Value, (float)green.Value, (float)blue.Value, 1f)
            : fallback;
    }

    private static decimal? OptionalNumber(ContentEntry entry, string name)
    {
        var parameter = entry.Parameter(name);
        if (parameter.IsFailure)
            return null;
        var number = parameter.Value.AsNumber(name);
        return number.IsSuccess ? number.Value : (decimal?)null;
    }

    /// <summary>The closest node a hand can reach, or null when the ground is empty there.</summary>
    private EntityId? NearestNode()
    {
        if (_store is null)
            return null;

        var position = EffectivePlayerPosition();
        EntityId? best = null;
        var bestDistance = long.MaxValue;
        foreach (var id in _store.With<ResourceNode>())
        {
            var location = _store.Get<Location>(id);
            if (location.IsFailure || !Interest.IsNear(
                    position, location.Value.Position, _interactionReach))
                continue;
            var distance = Math.Max(
                Math.Abs(position.X - location.Value.Position.X),
                Math.Abs(position.Y - location.Value.Position.Y));
            if (distance < bestDistance)
            {
                best = id;
                bestDistance = distance;
            }
        }

        return best;
    }

    private enum DeferredFruitHarvestRoute : byte
    {
        Direct,
        Deferred,
        Refused
    }

    /// <summary>
    /// Classifies a fruit node without losing the distinction between an
    /// unrelated/legacy direct harvest and an invalid declared activity. An
    /// invalid activity must never silently become a direct Harvesting.Take.
    /// </summary>
    private DeferredFruitHarvestRoute GetDeferredFruitHarvestRoute(EntityId handler)
    {
        if (_store is null || _catalog is null || FruitId is not { } fruit)
            return DeferredFruitHarvestRoute.Direct;

        var resource = _store.Get<ResourceNode>(handler);
        if (resource.IsFailure || resource.Value.Item != fruit)
            return DeferredFruitHarvestRoute.Direct;

        var activityId = ContentId.Parse($"{_eraName}.activity.harvest_fruit");
        var fetched = _catalog.Get(activityId);
        if (fetched.IsFailure)
            return DeferredFruitHarvestRoute.Direct;

        try
        {
            var parsed = ContentActivityDefinition.FromEntry(
                fetched.Value, _catalog.Version, _catalog);
            if (parsed.IsFailure
                || parsed.Value.Action != ContentActivityAction.Harvest
                || parsed.Value.Resource != fruit
                || parsed.Value.Quantity != 1)
                return DeferredFruitHarvestRoute.Refused;

            // A session without the runtime keeps the legacy direct behavior. A
            // modern session without the required production job, however, must
            // refuse rather than bypass the activity's job requirement.
            if (_activityRuntime is null)
                return DeferredFruitHarvestRoute.Direct;
            return HasFruitProductionJob(fruit)
                ? DeferredFruitHarvestRoute.Deferred
                : DeferredFruitHarvestRoute.Refused;
        }
        catch (Exception exception) when (exception is ArgumentException
            or InvalidOperationException or OverflowException or NullReferenceException)
        {
            Log($"contrat de récolte différée illisible : {exception.Message}");
            return DeferredFruitHarvestRoute.Refused;
        }
    }

    private bool HasFruitProductionJob(ContentId fruit)
    {
        if (_store is null || _catalog is null)
            return false;

        var occupation = _store.Get<Occupation>(_habitant);
        if (occupation.IsFailure)
            return false;
        var jobEntry = _catalog.Get(occupation.Value.Job);
        if (jobEntry.IsFailure || jobEntry.Value.Category != ContentCategory.Job)
            return false;
        var job = ContentJobDefinition.FromEntry(
            jobEntry.Value, _catalog.Version, _catalog);
        return job.IsSuccess && (job.Value.Produces == fruit || job.Value.ProducesAny);
    }

    /// <summary>Schedules an already validated fruit route. Failure is handled
    /// here and always consumes the interaction; it never falls through to the
    /// direct harvesting path.</summary>
    private void ScheduleDeferredFruitHarvest(EntityId handler)
    {
        var activityId = ContentId.Parse($"{_eraName}.activity.harvest_fruit");
        var scheduled = ScheduleActivity(activityId, handler);
        if (scheduled.IsFailure)
        {
            Log($"récolte différée refusée : {scheduled.Error?.Code} - "
                + $"{scheduled.Error?.Message}");
            SetNotice($"Récolte impossible : {scheduled.Error?.Code}");
            return;
        }

        Log($"récolte différée planifiée : {activityId}, cible {handler}, "
            + $"échéance {scheduled.Value.DueAt.Ticks}");
        SetNotice("Récolte planifiée : le fruit sera ramassé à l’échéance.");
    }

    /// <summary>
    /// Gathering: the closest node within reach, one unit per press. Fruit uses
    /// the deferred activity when supported; other nodes keep the atomic direct
    /// write so the ground never empties for nothing.
    /// </summary>
    private bool TryHarvest()
    {
        if (_store is null || NearestNode() is not { } handler)
            return false;

        var route = GetDeferredFruitHarvestRoute(handler);
        if (route == DeferredFruitHarvestRoute.Refused)
        {
            SetNotice("Récolte différée indisponible : activité de fruit invalide.");
            Log("récolte différée refusée : l’activité de fruit est invalide ou incompatible");
            return true;
        }
        if (route == DeferredFruitHarvestRoute.Deferred)
        {
            ScheduleDeferredFruitHarvest(handler);
            return true;
        }

        var _bush = handler;
        var gathered = Harvesting.Take(_store, _habitant, _bush);
        if (gathered.IsFailure)
        {
            SetNotice($"Rien à récolter : {gathered.Error?.Code}");
            Log($"récolte refusée : {gathered.Error?.Code} - {gathered.Error?.Message}");
            return true;
        }

        var left = Harvesting.Remaining(_store, _bush);
        var stock = Stocks.Quantity(_store, _habitant, gathered.Value);
        Log($"récolte : {gathered.Value.Value}, {left} restant(s) sur le gisement,"
            + $" réserve {stock.Value}");
        SetNotice(left == 0
            ? "Gisement vide : il disparaît."
            : $"Récolté. Il reste {left} sur le gisement.");

        if (left == 0)
        {
            if (_bushVisuals.Remove(_bush, out var visual))
                visual.QueueFree();
            _bushes.Remove(_bush);
        }

        return true;
    }

    /// <summary>
    /// E: ask the world to pick the stone up when it is close, or drop it where
    /// the player stands. Godot supplies the effective position; the world owns
    /// both the stone Location and the persistent CarriedBy component.
    /// </summary>
    private void TryInteract()
    {
        if (J06PanelVisible || _store is null)
            return;

        // A node within reach is gathered first: the ground is what the hand finds.
        if (TryHarvest())
            return;

        if (_stone == default)
            return;

        var carriedState = StoneCarriedResult;
        var playerCarriedState = StoneCarriedByPlayerResult;
        if (carriedState.IsFailure || playerCarriedState.IsFailure)
        {
            Log($"état porté de {_stoneLabel} illisible : "
                + $"{carriedState.Error?.Code ?? playerCarriedState.Error?.Code}");
            return;
        }

        if (carriedState.Value && !playerCarriedState.Value)
        {
            SetNotice($"{_stoneLabel} est portée par une autre entité.");
            return;
        }

        var playerPosition = EffectivePlayerPosition();
        var interaction = playerCarriedState.Value
            ? StoneInteractions.TryDrop(_store, _habitant, _stone, playerPosition)
            : StoneInteractions.TryPickUp(
                _store, _habitant, _stone, playerPosition, _interactionReach);
        if (interaction.IsFailure)
        {
            Log($"interaction avec {_stoneLabel} refusée : {interaction.Error?.Code}");
            return;
        }

        switch (interaction.Value)
        {
            case StoneInteractionStatus.PickedUp:
                Log($"{_stoneLabel} ramassée à ({playerPosition.X}, {playerPosition.Y})");
                SetNotice($"Ramassée : {_stoneLabel}.");
                break;
            case StoneInteractionStatus.Dropped:
                Log($"{_stoneLabel} déposée à ({playerPosition.X}, {playerPosition.Y})");
                SetNotice($"Déposée : {_stoneLabel}.");
                break;
            case StoneInteractionStatus.OutOfReach:
                SetNotice("Rien à portée de main.");
                break;
            case StoneInteractionStatus.NotCarried:
                Log($"{_stoneLabel} reste au sol : l'état porté est incohérent.");
                break;
        }
    }
    /// <summary>Logs where the stone is and whether it is carried.</summary>
    private void DumpStone(string moment)
    {
        if (_store is null || _stone == default)
            return;
        var stone = _store.Get<Location>(_stone);
        if (stone.IsSuccess)
            Log($"{_stoneLabel} ({moment}) : ({stone.Value.Position.X}, "
                + $"{stone.Value.Position.Y}){(StoneCarried ? ", portée" : ", au sol")}");
    }
    /// <summary>
    /// Social characters declared by the content document are mirrored by green
    /// squares. Walkers run in ai.wander; stationary characters keep their
    /// declared Location. The player never carries a Walker and is not drawn here.
    /// </summary>
    /// <summary>
    /// One green square for one social entity. The view never creates the entity.
    /// </summary>
    private void AddNpcVisual(EntityId id, WorldPosition position)
    {
        var visual = new ColorRect
        {
            Size = NpcSquareSize,
            Color = new Color(0.45f, 0.85f, 0.55f, 1f),
            MouseFilter = MouseFilterEnum.Ignore,
            Position = MapOrigin + new Vector2(
                position.X * PixelsPerUnit, position.Y * PixelsPerUnit)
                - NpcSquareSize / 2
        };
        AddChild(visual);
        _npcs.Add((id, visual));
    }

    private void SpawnNpcs()
    {
        if (_store is null)
            return;

        // Social characters were materialized from the content document. The
        // view only mirrors their persistent entities; it never invents a PNJ.
        DrawSocialNpcs(_store);
        Log($"{_npcs.Count} personnage(s) social(aux) affiché(s)");
    }
    /// <summary>
    /// ARCH-001 §13 steps 1 to 5: check the prerequisites (the player must
    /// stand in the camp), keep the session running, build the room at the
    /// zone's size, hide the 2D views and hand the frame to the room. The
    /// 2D views are hidden, never destroyed.
    /// </summary>
    private void TryEnterRoom()
    {
        if (_room is not null || _store is null || _session is null)
            return;

        var location = _store.Get<Location>(_habitant);
        if (!location.IsSuccess)
        {
            SetNotice($"Position illisible : {location.Error?.Code}");
            return;
        }

        var zone = Zones.At(_store, location.Value.Position);
        if (zone.IsFailure || zone.Value != _campZone)
        {
            Log("transition refusée : le joueur n'est pas dans le camp");
            SetNotice("La salle 3D s'ouvre depuis le camp.");
            return;
        }

        var bounds = _store.Get<Zone>(_campZone);
        if (bounds.IsFailure)
        {
            SetNotice($"Camp illisible : {bounds.Error?.Code}");
            return;
        }

        var area = bounds.Value.Bounds;
        _room = new RoomView(area, location.Value.Position);
        GetTree().Root.AddChild(_room);
        Hide2D();
        ApplyPlayerAppearance();
        var stoneAtEntry = _store.Get<Location>(_stone);
        _room.SetStoneVisible(stoneAtEntry.IsSuccess);
        if (stoneAtEntry.IsSuccess)
            _room.SetStonePosition(stoneAtEntry.Value.Position);
        _room.SetStoneColor(_stoneColor);
        ResetMovementFraction();
        Log($"transition vers 3D : salle du camp à "
            + $"({location.Value.Position.X}, {location.Value.Position.Y})");
        Log($"salle 3D construite : sol "
            + $"{area.MaxX - area.MinX + 1}x{area.MaxY - area.MinY + 1} unités");
    }
    /// <summary>
    /// ARCH-001 §13 step 6: the cube's whole-unit position goes back to the
    /// owner module, then the 2D views return. A refused write is logged and
    /// shown, but never traps the player inside the room.
    /// </summary>
    private void ExitRoom()
    {
        if (_room is null || _store is null)
            return;

        var reconciled = _room.GetWorldPosition();

        // The room hands back a position taken while it ran. Reconciliation
        // deliberately does not apply the one-cell step rule, but it uses the
        // same collision and ground-stone checks before the engine owns the write.
        var reconciliation = PlayerSteps.Reconcile(
            _store, _habitant, _stone == default ? (EntityId?)null : _stone, reconciled);
        if (reconciliation.IsFailure
            || reconciliation.Value != PlayerStepStatus.Moved)
        {
            var why = reconciliation.IsFailure
                ? reconciliation.Error?.Code
                : reconciliation.Value == PlayerStepStatus.StoneBlocked
                    ? "pierre au sol"
                    : "collision";
            SetNotice("Sortie de la salle refusée : impossible de reprendre cette position.");
            Log($"retour vers 2D : position réconciliée ({reconciled.X}, {reconciled.Y})"
                + $" refusée ({why}), la position 2D est conservée");
            _room.QueueFree();
            _room = null;
            Show2D();
            ResetMovementFraction();
            UpdatePlayerVisual();
            return;
        }

        Log($"retour vers 2D : position réconciliée "
            + $"({reconciled.X}, {reconciled.Y})");
        SynchronizeDynamicRegions();

        _room.QueueFree();
        _room = null;
        Show2D();
        ResetMovementFraction();
        UpdatePlayerVisual();
    }
    /// <summary>
    /// Mode switches: Enter enters the room (edge-triggered so a held key
    /// cannot loop), Escape leaves it. The --transition-test hook does the
    /// same through the same methods, one attempt each, so a headless run
    /// covers both directions without synthetic key events.
    /// </summary>
    private void PollRoomSwitch()
    {
        var enterDown = Input.IsPhysicalKeyPressed(Key.Enter)
            || Input.IsPhysicalKeyPressed(Key.KpEnter);
        var roomInputSuppressed = J06PanelVisible || _j06InputHandledThisFrame;
        if (!roomInputSuppressed && enterDown && !_enterWasDown && _room is null)
            TryEnterRoom();
        _enterWasDown = enterDown;

        var escapeDown = Input.IsPhysicalKeyPressed(Key.Escape);
        if (!roomInputSuppressed && escapeDown && !_escapeWasDown && _room is not null)
            ExitRoom();
        _escapeWasDown = escapeDown;

        if (_session?.LastCompletedTickIndex is not { } tick)
            return;

        if (_testEnterAtTick is { } enterAt && !_testEntered && tick >= enterAt)
        {
            _testEntered = true;
            TryEnterRoom();
            _hooks.Check(_room is not null, "la salle 3D doit s'ouvrir au tick demandé");
            Log($"transition : entrée tentée au tick {tick}, salle ouverte = {_room is not null}");
        }

        if (_testExitAtTick is { } exitAt && !_testExited && tick >= exitAt)
        {
            _testExited = true;
            ExitRoom();
            _hooks.Check(_room is null, "la salle doit se fermer au tick demandé");
            Log($"transition : {_hooks.Summary()}");
            GetTree().Quit(_hooks.Passed ? 0 : 1);
        }

        // --activity-test: walk the whole loop through the same methods the
        // key uses: refuse a pick up out of reach, approach, pick up in 2D,
        // enter the room, drop in 3D, then pick up again while carrying.
        if (_activityTest && !_activityMoved && tick >= 2)
        {
            _activityMoved = true;
            if (_store is not null)
            {
                TryInteract();
                var stone = _store.Get<Location>(_stone);
                _hooks.Check(!StoneCarried && stone.IsSuccess
                    && stone.Value.Position == new WorldPosition(30, 30),
                    "activité hors portée : pierre inchangée et non portée");
                Log("hook de test : ramassage hors portée refusé");

                _ = _store.Set(_habitant,
                    new Location(new WorldPosition(31, 30)));
                Log("hook de test : joueur à (31, 30), à côté de la pierre");
            }
        }

        if (_activityTest && _activityStep < 4 && tick >= 3 + _activityStep)
        {
            if (_activityStep == 1)
                TryEnterRoom();
            else
                TryInteract();
            _activityStep++;

            // The sequence is: pick up, enter the room, drop, pick up again. Each
            // step is checked for the carrying state it must leave behind.
            var expectedCarried = _activityStep is 1 or 2 or 4;
            _hooks.Check(StoneCarriedByPlayer == expectedCarried,
                $"activité étape {_activityStep} : portée par le joueur = "
                + $"{StoneCarriedByPlayer}, attendu {expectedCarried}");
            if (_activityStep == 4)
                Log($"activité : {_hooks.Summary()}");
            DumpStone($"activité étape {_activityStep}");
            if (_activityStep == 4)
                GetTree().Quit(_hooks.Passed ? 0 : 1);
        }

        // --collision-test: the step into the water and the step onto the
        // resting stone must both be refused before entry, while an open
        // cell still takes the step.
        if (_collisionTest)
            RunCollisionTest(tick);

        // --economy-test: a job from the catalog, a stocked resource and
        // one exchange between the player and a wandering NPC.
        if (_economyTest)
            RunEconomyTest(tick);

        // --social-test: exercise the same commands as the player keys,
        // including the refusals that must not change the world.
        if (_socialTest && !_socialTestDone && tick >= 2)
        {
            _socialTestDone = true;
            RunSocialTest();
        }

        // --events-test: one real birth travelling through the dispatcher
        // to the host's own subscriber.
        if (_eventsTest)
            RunEventsTest(tick);

        // --world-test: the terrain of each zone, a node gathered dry, and a node
        // left alone that fills up again.
        if (_worldTest)
            RunWorldTest(tick);

        // --deferred-activity-test: schedule the real fruit activity and let the
        // registered runtime apply it; the direct E path above is untouched.
        if (_deferredActivityTest)
            RunDeferredActivityTest(tick);
    }

    /// <summary>Creates the climate only for a new world.</summary>
    private void CreateInitialClimate()
    {
        var store = RequireStore();
        var climate = store.Create();
        if (!climate.IsSuccess)
            throw new InvalidOperationException(
                $"Création du climat impossible : {climate.Error?.Code}");
        _climate = climate.Value;
        if (!store.Set(_climate,
                new Climate(Season.Spring, WeatherKind.Clear)).IsSuccess)
            throw new InvalidOperationException("Initialisation du climat impossible");
        Log($"saison initiale : {SeasonLabel(Season.Spring)}");
    }
}
