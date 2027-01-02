using Godot;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Activities;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.World;

namespace Libert.Host;

public partial class Main
{
    private J06ActivityPanel? _j06Panel;
    private bool _j06KeyWasDown;
    private bool _j06EnterWasDown;
    private bool _j06EscapeWasDown;
    private bool _j06UpWasDown;
    private bool _j06DownWasDown;
    private bool _j06InputHandledThisFrame;

    private bool _j06ActivityTest;
    private int _j06ActivityStage;
    private long _j06ActivityLastTick = -1;
    private EntityId _j06ActivityNode;
    private long _j06ActivityStockBefore;
    private int _j06ActivityQuantityBefore;

    private bool J06PanelVisible => _j06Panel?.Visible == true;

    /// <summary>Poll the player-facing J06 entry point without synthesizing
    /// domain events. The same method is used by the headless hook.</summary>
    private void PollJ06Commands()
    {
        _j06InputHandledThisFrame = false;
        if (_session is null || _catalog is null)
            return;

        var typing = GetViewport().GuiGetFocusOwner() is LineEdit;
        var jDown = Input.IsPhysicalKeyPressed(Key.J) && !typing;
        var enterDown = (Input.IsPhysicalKeyPressed(Key.Enter)
            || Input.IsPhysicalKeyPressed(Key.KpEnter)) && !typing;
        var escapeDown = Input.IsPhysicalKeyPressed(Key.Escape) && !typing;
        var upDown = Input.IsPhysicalKeyPressed(Key.Up) && !typing;
        var downDown = Input.IsPhysicalKeyPressed(Key.Down) && !typing;

        var openedOrClosed = false;
        if (jDown && !_j06KeyWasDown)
        {
            _j06InputHandledThisFrame = true;
            openedOrClosed = true;
            if (J06PanelVisible)
                _j06Panel!.Hide();
            else
                OpenJ06Panel();
        }

        if (J06PanelVisible && !openedOrClosed)
        {
            if (escapeDown && !_j06EscapeWasDown)
            {
                _j06InputHandledThisFrame = true;
                _j06Panel!.Hide();
            }
            else if (enterDown && !_j06EnterWasDown)
            {
                _j06InputHandledThisFrame = true;
                ExecuteSelectedJ06Activity();
            }
            else if (upDown && !_j06UpWasDown)
            {
                _j06InputHandledThisFrame = true;
                _j06Panel!.SelectRelative(-1);
            }
            else if (downDown && !_j06DownWasDown)
            {
                _j06InputHandledThisFrame = true;
                _j06Panel!.SelectRelative(1);
            }
        }

        _j06KeyWasDown = jDown;
        _j06EnterWasDown = enterDown;
        _j06EscapeWasDown = escapeDown;
        _j06UpWasDown = upDown;
        _j06DownWasDown = downDown;
    }

    private J06ActivityPanel EnsureJ06Panel()
    {
        if (_j06Panel is not null)
            return _j06Panel;

        var panel = new J06ActivityPanel();
        panel.ExecuteRequested += ExecuteSelectedJ06Activity;
        panel.CollectorAssignmentRequested += AssignJ06Collector;
        panel.Closed += () => _j06InputHandledThisFrame = true;
        _j06Panel = panel;
        AddChild(panel);
        return panel;
    }

    private void OpenJ06Panel()
    {
        if (_catalog is null)
            return;
        var panel = EnsureJ06Panel();
        var entries = _catalog.Entries
            .Where(entry => entry.Category == ContentCategory.Activity
                && entry.Id.Value.StartsWith($"{_eraName}.activity.j06_a", StringComparison.Ordinal))
            .OrderBy(entry => entry.Id.Value, StringComparer.Ordinal)
            .ToArray();
        panel.SetActivities(entries);
        var assignId = ContentId.Parse($"{_eraName}.activity.assign_collector");
        panel.SetCollectorAssignmentAvailable(_catalog.Get(assignId).IsSuccess);
        panel.SetStatus(entries.Length == 0
            ? "Aucune fiche J06 dans cette ère."
            : $"{entries.Length} gestes disponibles.");
        panel.Show();
        KeepStatusOnTop();
    }

    /// <summary>Execute the selected fiche through the public host entry point.
    /// The target is only a selection hint; ContentActivityExecutor validates
    /// its type, resource, reach and all preconditions again.</summary>
    public void ExecuteSelectedJ06Activity()
    {
        if (_j06Panel?.SelectedActivityId is not { } rawId
            || !ContentId.TryParse(rawId, out var activityId)
            || _catalog is null)
            return;

        var fetched = _catalog.Get(activityId);
        if (fetched.IsFailure)
        {
            ShowJ06Failure(fetched.Error!);
            return;
        }
        var parsed = ContentActivityDefinition.FromEntry(
            fetched.Value, _catalog.Version, _catalog);
        if (parsed.IsFailure)
        {
            ShowJ06Failure(parsed.Error!);
            return;
        }

        var target = FindJ06Target(parsed.Value);
        var result = ExecuteActivityImmediate(activityId, target);
        if (result.IsFailure)
        {
            ShowJ06Failure(result.Error!);
            return;
        }
        if (result.Value.Status != ActivityResultStatus.Completed)
        {
            ShowJ06Failure(result.Value.Error ?? new Libert.Core.Results.Error(
                "activity.invalid_result", "Le geste n’a pas abouti.",
                Libert.Core.Results.ErrorSeverity.Error));
            return;
        }

        var risk = result.Value.Events.OfType<ContentActivityRiskResolved>().SingleOrDefault();
        var outcome = risk is null ? "exécuté" : risk.Success ? "réussi" : "échoué";
        var message = $"{activityId.Value} : {outcome}";
        SetNotice(message);
        _j06Panel.SetStatus(message);
        Log($"geste J06 : {message}, cible {target?.Value.ToString() ?? "aucune"}");
        RefreshJ06Views();
    }

    private void AssignJ06Collector()
    {
        if (_catalog is null)
            return;
        var activityId = ContentId.Parse($"{_eraName}.activity.assign_collector");
        var result = ExecuteActivityImmediate(activityId);
        if (result.IsFailure || result.Value.Status != ActivityResultStatus.Completed)
        {
            ShowJ06Failure(result.IsFailure
                ? result.Error!
                : result.Value.Error ?? new Libert.Core.Results.Error(
                    "activity.invalid_result", "L’affectation du métier a été refusée.",
                    Libert.Core.Results.ErrorSeverity.Error));
            return;
        }
        var message = $"{activityId.Value} : métier polyvalent assigné";
        SetNotice(message);
        _j06Panel?.SetStatus(message);
        Log($"geste J06 : {message}");
    }

    private void ShowJ06Failure(Libert.Core.Results.Error error)
    {
        var message = $"{error.Code} — {error.Message}";
        SetNotice(message);
        _j06Panel?.SetStatus(message);
        Log($"geste J06 refusé : {message}");
    }

    private EntityId? FindJ06Target(ContentActivityDefinition definition)
    {
        if (_store is null || _catalog is null)
            return null;
        if (definition.Action == ContentActivityAction.Transport
            && definition.Mode == "deliver_stock")
        {
            if (definition.Destination is not { } destinationName)
                return null;
            var destination = Zones.Named(_store, destinationName);
            return destination.IsSuccess ? destination.Value : null;
        }
        if (definition.Action is ContentActivityAction.Sort
            or ContentActivityAction.SortByState
            or ContentActivityAction.AssignJob
            or ContentActivityAction.AddStock)
            return null;

        // When a carried charge is eligible, it is the next target: executing
        // the same fiche again is how the player drops it at the destination.
        if (definition.Action == ContentActivityAction.Transport
            && definition.Destination is not null)
        {
            foreach (var id in _store.With<CarriedBy>()
                         .OrderBy(id => id.Value.ToString("D"), StringComparer.Ordinal))
            {
                var carried = _store.Get<CarriedBy>(id);
                if (carried.IsFailure || carried.Value.Carrier != _habitant)
                    continue;
                if (TryGetJ06Item(id, out var item)
                    && IsJ06TargetCompatible(definition, item))
                    return id;
            }
        }

        EntityId? best = null;
        var bestDistance = long.MaxValue;
        var bestId = string.Empty;
        var player = EffectivePlayerPosition();

        void Consider(EntityId candidate, ContentId item)
        {
            if (candidate == _habitant || !IsJ06TargetCompatible(definition, item))
                return;
            var location = _store.Get<Location>(candidate);
            if (location.IsFailure)
                return;
            var distance = Math.Max(
                Math.Abs(player.X - location.Value.Position.X),
                Math.Abs(player.Y - location.Value.Position.Y));
            var id = candidate.Value.ToString("D");
            if (distance < bestDistance
                || distance == bestDistance && string.CompareOrdinal(id, bestId) < 0)
            {
                best = candidate;
                bestDistance = distance;
                bestId = id;
            }
        }

        foreach (var id in _store.With<ResourceNode>())
        {
            var node = _store.Get<ResourceNode>(id);
            if (node.IsSuccess)
                Consider(id, node.Value.Item);
        }

        // Plain item entities (the camp stone is one) are valid transport and
        // storage targets too. NPCs and non-item definitions are never guessed
        // to be a resource just because they have a Location.
        foreach (var id in _store.All())
        {
            if (_store.Get<ResourceNode>(id).IsSuccess
                || _store.Get<CharacterIdentity>(id).IsSuccess)
                continue;
            var info = _store.GetEntity(id);
            if (info.IsFailure || info.Value.DefinitionId is not { } definitionId)
                continue;
            var item = _catalog.Get(definitionId);
            if (item.IsSuccess && item.Value.Category == ContentCategory.Item)
                Consider(id, definitionId);
        }
        return best;
    }

    private bool IsJ06TargetCompatible(ContentActivityDefinition definition, ContentId item)
    {
        if (definition.Action != ContentActivityAction.Transport)
            return definition.Resource is null || definition.Resource == item;
        if (definition.Resource is { } expected && expected != item)
            return false;
        return definition.AcceptedResources.Length == 0
            || definition.AcceptedResources.Contains(item);
    }

    private bool TryGetJ06Item(EntityId candidate, out ContentId item)
    {
        item = default;
        if (_store is null || _catalog is null)
            return false;
        var node = _store.Get<ResourceNode>(candidate);
        if (node.IsSuccess)
        {
            item = node.Value.Item;
            return true;
        }
        if (_store.Get<CharacterIdentity>(candidate).IsSuccess)
            return false;
        var info = _store.GetEntity(candidate);
        if (info.IsFailure || info.Value.DefinitionId is not { } definitionId)
            return false;
        var definition = _catalog.Get(definitionId);
        if (definition.IsFailure || definition.Value.Category != ContentCategory.Item)
            return false;
        item = definitionId;
        return true;
    }

    private void RefreshJ06Views()
    {
        if (_store is null)
            return;
        foreach (var id in _bushes.ToArray())
        {
            if (_store.Contains(id))
                continue;
            if (_bushVisuals.Remove(id, out var visual))
                visual.QueueFree();
            _bushes.Remove(id);
        }
        UpdateBushVisuals();
        UpdateStoneState();
    }

    /// <summary>Keep every carried resource node or plain object at its
    /// carrier's position, not only the legacy camp stone.</summary>
    private void UpdateCarriedObjects()
    {
        if (_store is null)
            return;
        foreach (var id in _store.With<CarriedBy>())
        {
            var carried = _store.Get<CarriedBy>(id);
            if (carried.IsFailure || carried.Value.Carrier != _habitant)
                continue;
            _ = CarriedObjectInteractions.FollowCarrier(_store, _habitant, id);
        }
    }

    /// <summary>Headless proof of the real panel and immediate host entry point.</summary>
    private void RunJ06ActivityTest(long tick)
    {
        if (!_j06ActivityTest || tick == _j06ActivityLastTick || tick < 2)
            return;
        _j06ActivityLastTick = tick;

        switch (_j06ActivityStage)
        {
            case 0:
                _j06ActivityStage = 1;
                StartJ06ActivityTest();
                return;
            case 1:
                _j06ActivityStage = 2;
                CheckJ06ActivityTest();
                return;
            case 2:
                _j06ActivityStage = 3;
                CheckJ06StockDeliveryTest();
                return;
            default:
                Log($"activité J06 : {_hooks.Summary()}");
                GetTree().Quit(_hooks.Passed ? 0 : 1);
                return;
        }
    }

    private void StartJ06ActivityTest()
    {
        if (_store is null || _catalog is null || _activityRuntime is null)
        {
            _hooks.Check(false, "le hook J06 a besoin d’un monde et d’un runtime initialisés");
            GetTree().Quit(1);
            return;
        }
        var panel = EnsureJ06Panel();
        var entries = _catalog.Entries
            .Where(entry => entry.Category == ContentCategory.Activity
                && entry.Id.Value.StartsWith("prehistoire.activity.j06_a", StringComparison.Ordinal))
            .OrderBy(entry => entry.Id.Value, StringComparer.Ordinal)
            .ToArray();
        panel.SetActivities(entries);
        panel.SetCollectorAssignmentAvailable(true);
        panel.Show();
        _hooks.Check(panel.ActivityCount == 25,
            $"le panneau doit lister les 25 fiches (vu {panel.ActivityCount})");
        AssignJ06Collector();
        var occupation = _store.Get<Occupation>(_habitant);
        _hooks.Check(occupation.IsSuccess
                && occupation.Value.Job == ContentId.Parse("prehistoire.job.collector"),
            "le bouton du panneau doit assigner le métier polyvalent");

        EntityId? selected = null;
        foreach (var id in _store.With<ResourceNode>())
        {
            var node = _store.Get<ResourceNode>(id);
            if (node.IsFailure || node.Value.Item != ContentId.Parse("prehistoire.item.argile"))
                continue;
            selected = id;
            var location = _store.Get<Location>(id);
            if (location.IsSuccess)
                _ = _store.Set(_habitant, location.Value);
            break;
        }
        if (selected is not { } nodeId)
        {
            _hooks.Check(false, "le gisement d’argile du hook doit exister");
            GetTree().Quit(1);
            return;
        }

        _j06ActivityNode = nodeId;
        _j06ActivityStockBefore = Stocks.Quantity(
            _store, _habitant, ContentId.Parse("prehistoire.item.argile")).Value;
        _j06ActivityQuantityBefore = _store.Get<ResourceNode>(nodeId).Value.Quantity;
        panel.SelectActivity("prehistoire.activity.j06_a01");
        _hooks.Check(panel.SelectedActivityId == "prehistoire.activity.j06_a01",
            "le hook doit sélectionner la première fiche par son identifiant");
        Log("activité J06 : panneau ouvert, 25 fiches, argile sélectionnée");
    }

    private void CheckJ06StockDeliveryTest()
    {
        if (_store is null || _catalog is null || _j06Panel is null)
            return;
        var camp = Zones.Named(_store, "camp");
        if (camp.IsFailure)
        {
            _hooks.Check(false, $"le camp du hook J06 est introuvable ({camp.Error?.Code})");
            return;
        }
        var resource = ContentId.Parse("prehistoire.item.argile");
        var actorBefore = Stocks.Quantity(_store, _habitant, resource);
        var campBefore = Stocks.Quantity(_store, camp.Value, resource);
        _j06Panel.SelectActivity("prehistoire.activity.j06_a25");
        _hooks.Check(_j06Panel.SelectedActivityId == "prehistoire.activity.j06_a25",
            "le hook doit sélectionner la fiche de livraison du stock");
        _hooks.Check(actorBefore.IsSuccess && actorBefore.Value > 0,
            "le hook doit avoir une argile à livrer après le ramassage");

        ExecuteSelectedJ06Activity();

        var actorAfter = Stocks.Quantity(_store, _habitant, resource);
        var campAfter = Stocks.Quantity(_store, camp.Value, resource);
        _hooks.Check(actorAfter.IsSuccess && campAfter.IsSuccess
                && actorAfter.Value == 0
                && campAfter.Value == campBefore.Value + actorBefore.Value,
            $"A25 doit transférer {actorBefore.Value} argile du joueur au camp "
            + $"({campBefore.Value} -> {(campAfter.IsSuccess ? campAfter.Value.ToString() : campAfter.Error?.Code)})");
        Log($"activité J06 : livraison du stock, argile joueur {actorAfter.Value}, camp {campAfter.Value}");
    }

    private void CheckJ06ActivityTest()
    {
        if (_store is null)
            return;
        ExecuteSelectedJ06Activity();
        var stock = Stocks.Quantity(_store, _habitant,
            ContentId.Parse("prehistoire.item.argile"));
        var remaining = Harvesting.Remaining(_store, _j06ActivityNode);
        _hooks.Check(stock.IsSuccess && stock.Value == _j06ActivityStockBefore + 1,
            $"le geste immediat doit ajouter une argile ({_j06ActivityStockBefore} -> "
            + $"{(stock.IsSuccess ? stock.Value.ToString() : stock.Error?.Code)})");
        _hooks.Check(remaining == _j06ActivityQuantityBefore - 1,
            $"le geste immediat doit retirer une argile du gisement "
            + $"({_j06ActivityQuantityBefore} -> {remaining})");
        _hooks.Check(_activityRuntime?.LastError is null,
            $"le runtime immediate ne doit pas signaler d’erreur "
            + $"({_activityRuntime?.LastError?.Code ?? "aucune"})");
        Log($"activité J06 : argile {stock.Value} et gisement {remaining}");
    }
}
