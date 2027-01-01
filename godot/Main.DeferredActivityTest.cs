using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Godot;
using Libert.Characters;
using Libert.Composition;
using Libert.Core.Activities;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.Simulation.Activities;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// Headless proof for the J06 vertical slice "ramasser". The hook uses the real
/// E interaction to schedule the prehistoric fruit activity, then lets the
/// registered simulation runtime apply it instead of harvesting inline.
/// </summary>
public partial class Main
{
    private bool _deferredActivityTest;
    private long _deferredActivityLastTick = -1;
    private bool _deferredActivityScheduled;
    private long _deferredActivityScheduledTick = -1;
    private bool _deferredActivityFinished;
    private EntityId _deferredActivityNode;
    private ContentId _deferredActivityId;
    private ContentId _deferredActivityFruit;
    private long _deferredActivityStockBefore;
    private int _deferredActivityNodeQuantityBefore;
    private long _deferredActivityDueAt;

    private void RunDeferredActivityTest(long tick)
    {
        if (_deferredActivityFinished || tick == _deferredActivityLastTick)
            return;

        if (_store is null || _habitant == default || _session is null
            || _activityRuntime is null || _catalog is null)
        {
            _hooks.Check(false, "le hook d’activité différée a besoin d’un monde initialisé");
            FinishDeferredActivityTest();
            return;
        }

        _deferredActivityLastTick = tick;
        if (!_deferredActivityScheduled)
        {
            StartDeferredActivityTest(tick);
            return;
        }

        // ActivityRuntime reads the instant at the start of a tick. The last
        // completed tick therefore started at CurrentInstant - Step. Before
        // that instant reaches DueAt, the queue and the world must be unchanged.
        var lastTickStartedAt = _session.Clock.CurrentInstant.Ticks
            - _session.Clock.Step.Ticks;
        if (lastTickStartedAt < _deferredActivityDueAt)
        {
            if (tick > _deferredActivityScheduledTick + 16)
            {
                _hooks.Check(false, "le hook d’activité différée a dépassé son délai de ticks");
                FinishDeferredActivityTest();
                return;
            }

            var stock = Stocks.Quantity(_store, _habitant, _deferredActivityFruit);
            _hooks.Check(_activityRuntime.PendingCount == 1,
                $"avant l’échéance { _deferredActivityDueAt }, la file doit contenir l’effet "
                + $"(vu {_activityRuntime.PendingCount})");
            _hooks.Check(stock.IsSuccess
                    && stock.Value == _deferredActivityStockBefore,
                $"avant l’échéance, le stock doit rester à {_deferredActivityStockBefore} "
                + $"(vu {(stock.IsSuccess ? stock.Value.ToString() : stock.Error?.Code)})");
            _hooks.Check(Harvesting.Remaining(_store, _deferredActivityNode)
                    == _deferredActivityNodeQuantityBefore,
                "avant l’échéance, le gisement ne doit pas être récolté");
            Log($"activité différée : avant échéance {_deferredActivityDueAt}, "
                + $"tick {tick}, file {_activityRuntime.PendingCount}");
            return;
        }

        // A tick whose start instant reached DueAt has now completed. The
        // runtime must have consumed exactly this effect and applied harvest.
        var finalStock = Stocks.Quantity(_store, _habitant, _deferredActivityFruit);
        var remaining = Harvesting.Remaining(_store, _deferredActivityNode);
        _hooks.Check(_activityRuntime.PendingCount == 0,
            $"à l’échéance {_deferredActivityDueAt}, la file doit être vide "
            + $"(vue {_activityRuntime.PendingCount})");
        _hooks.Check(finalStock.IsSuccess
                && finalStock.Value == _deferredActivityStockBefore + 1,
            $"ramasser doit ajouter un fruit au stock {_deferredActivityStockBefore} -> "
            + $"{_deferredActivityStockBefore + 1} "
            + $"(vu {(finalStock.IsSuccess ? finalStock.Value.ToString() : finalStock.Error?.Code)})");
        _hooks.Check(remaining == _deferredActivityNodeQuantityBefore - 1,
            $"ramasser doit retirer une unité du gisement "
            + $"({_deferredActivityNodeQuantityBefore} -> "
            + $"{_deferredActivityNodeQuantityBefore - 1}, vu {remaining})");
        _hooks.Check(_activityRuntime.LastError is null,
            $"le runtime ne doit pas signaler d’erreur "
            + $"({_activityRuntime.LastError?.Code ?? "aucune"})");

        Log($"activité différée : {_deferredActivityId} appliqué au tick {tick}, "
            + $"échéance {_deferredActivityDueAt}, stock "
            + $"{_deferredActivityStockBefore} -> "
            + $"{(finalStock.IsSuccess ? finalStock.Value.ToString() : "illisible")}, "
            + $"gisement {_deferredActivityNodeQuantityBefore} -> {remaining}");
        if (!CheckLegacyDirectFruitFallback())
        {
            FinishDeferredActivityTest();
            return;
        }
        Log($"activité différée : {_hooks.Summary()}");
        FinishDeferredActivityTest();
    }

    private void StartDeferredActivityTest(long tick)
    {
        var store = _store!;
        var runtime = _activityRuntime!;
        var catalog = _catalog!;
        var activityId = ContentId.Parse($"{_eraName}.activity.harvest_fruit");
        var fruit = ContentId.Parse(FruitEntryId);

        var fetched = catalog.Get(activityId);
        if (fetched.IsFailure)
        {
            _hooks.Check(false, $"l’activité {activityId} doit exister "
                + $"({fetched.Error?.Code})");
            FinishDeferredActivityTest();
            return;
        }

        var parsed = ContentActivityDefinition.FromEntry(
            fetched.Value, catalog.Version, catalog);
        if (parsed.IsFailure)
        {
            _hooks.Check(false, $"l’activité {activityId} doit être valide "
                + $"({parsed.Error?.Code})");
            FinishDeferredActivityTest();
            return;
        }

        if (!_hooks.Check(
                parsed.Value.Action == ContentActivityAction.Harvest
                && parsed.Value.Resource == fruit
                && parsed.Value.Quantity == 1,
                $"{activityId} doit être harvest de {fruit}, quantité 1"))
        {
            FinishDeferredActivityTest();
            return;
        }

        var occupation = store.Get<Occupation>(_habitant);
        if (!_hooks.Check(occupation.IsSuccess
                && occupation.Value.Job == ContentId.Parse(GathererJobId),
            $"le joueur neuf doit avoir le métier {GathererJobId}"))
        {
            FinishDeferredActivityTest();
            return;
        }

        if (!_hooks.Check(runtime.PendingCount == 0,
            "le hook part avec une file d’activités vide"))
        {
            FinishDeferredActivityTest();
            return;
        }

        EntityId? selected = null;
        foreach (var id in store.With<ResourceNode>())
        {
            var resource = store.Get<ResourceNode>(id);
            var location = store.Get<Location>(id);
            if (resource.IsFailure || location.IsFailure
                || resource.Value.Item != fruit || resource.Value.Quantity < 2)
                continue;

            selected = id;
            var placed = store.Set(_habitant, location.Value);
            if (placed.IsFailure)
            {
                _hooks.Check(false, $"le joueur doit atteindre le gisement {id} "
                    + $"({placed.Error?.Code})");
                FinishDeferredActivityTest();
                return;
            }
            break;
        }

        if (selected is not { } node)
        {
            _hooks.Check(false, $"un gisement de {fruit} doit être disponible");
            FinishDeferredActivityTest();
            return;
        }

        var nodeResource = store.Get<ResourceNode>(node);
        var stockBefore = Stocks.Quantity(store, _habitant, fruit);
        if (nodeResource.IsFailure || stockBefore.IsFailure)
        {
            _hooks.Check(false, "le gisement et le stock initiaux doivent être lisibles");
            FinishDeferredActivityTest();
            return;
        }

        _deferredActivityNode = node;
        _deferredActivityId = activityId;
        _deferredActivityFruit = fruit;
        _deferredActivityStockBefore = stockBefore.Value;
        _deferredActivityNodeQuantityBefore = nodeResource.Value.Quantity;

        if (!CheckMissingJobDoesNotUseDirectHarvest(node)
            || !CheckSchedulingFailureDoesNotUseDirectHarvest(node)
            || !CheckInvalidFruitActivityDoesNotUseDirectHarvest(node))
        {
            FinishDeferredActivityTest();
            return;
        }

        // E outside reach must not schedule or harvest the fruit. Use a position
        // far from every resource and the camp stone, then return to the node.
        var nodeLocation = store.Get<Location>(node);
        var movedAway = nodeLocation.IsSuccess && store.Set(
            _habitant, new Location(new WorldPosition(-100, -100))).IsSuccess;
        if (!movedAway)
        {
            _hooks.Check(false, "le joueur doit pouvoir se placer hors portée du fruit");
            FinishDeferredActivityTest();
            return;
        }
        TryInteract();
        var outOfRangeQueueEmpty = _hooks.Check(runtime.PendingCount == 0,
            "E hors portée ne doit pas planifier de récolte");
        var stockAfterOutOfRange = Stocks.Quantity(store, _habitant, fruit);
        var outOfRangeWorldUnchanged = _hooks.Check(
            stockAfterOutOfRange.IsSuccess
                && stockAfterOutOfRange.Value == _deferredActivityStockBefore
                && Harvesting.Remaining(store, node) == _deferredActivityNodeQuantityBefore,
            "E hors portée ne doit modifier ni le stock ni le gisement");
        if (!outOfRangeQueueEmpty || !outOfRangeWorldUnchanged)
        {
            FinishDeferredActivityTest();
            return;
        }
        if (!store.Set(_habitant, nodeLocation.Value).IsSuccess)
        {
            _hooks.Check(false, "le joueur doit revenir à portée du fruit");
            FinishDeferredActivityTest();
            return;
        }

        // Exercise the actual player entry point. This must route only the fruit
        // through ScheduleActivity; the direct path remains covered separately.
        TryInteract();
        _deferredActivityScheduledTick = tick;
        var queued = store.Get<DeferredActivityEffectQueue>(_habitant);
        var pending = queued.IsSuccess ? queued.Value.Effects : [];
        if (!_hooks.Check(pending.Length == 1,
                "E doit planifier exactement une récolte différée sur le fruit"))
        {
            FinishDeferredActivityTest();
            return;
        }
        _deferredActivityScheduled = true;
        var scheduled = pending[0];
        _deferredActivityDueAt = scheduled.DueAt.Ticks;

        _hooks.Check(scheduled.EffectId == ActivityRuntime.HarvestEffectId,
            "la demande doit produire l’effet activity.harvest");
        _hooks.Check(scheduled.Context.Definition.Id == activityId
                && scheduled.Context.Target == node,
            "la demande doit conserver l’activité et le gisement cibles");
        _hooks.Check(scheduled.DueAt.Ticks
                == scheduled.Context.Instant.Ticks
                    + ActivityRuntimeComposition.DefaultDelay.Ticks,
            "l’échéance doit être une seconde de simulation après la demande");
        _hooks.Check(runtime.PendingCount == 1,
            "planifier doit laisser exactement un effet en file");
        var stockAfterSchedule = Stocks.Quantity(store, _habitant, fruit);
        if (!_hooks.Check(stockAfterSchedule.IsSuccess
                && stockAfterSchedule.Value == _deferredActivityStockBefore
                && Harvesting.Remaining(store, node) == _deferredActivityNodeQuantityBefore,
            "planifier ne doit pas appliquer la récolte inline"))
        {
            FinishDeferredActivityTest();
            return;
        }

        Log($"activité différée : {_deferredActivityId} planifié sur {node}, "
            + $"échéance {_deferredActivityDueAt}, stock "
            + $"{_deferredActivityStockBefore}, gisement "
            + $"{_deferredActivityNodeQuantityBefore}");
    }

    private bool CheckLegacyDirectFruitFallback()
    {
        var store = _store!;
        var runtime = _activityRuntime!;
        var stockBefore = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
        var remainingBefore = Harvesting.Remaining(store, _deferredActivityNode);
        var passed = false;
        try
        {
            _activityRuntime = null;
            var route = GetDeferredFruitHarvestRoute(_deferredActivityNode);
            var handled = TryHarvest();
            var stockAfter = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
            var remainingAfter = Harvesting.Remaining(store, _deferredActivityNode);
            passed = route == DeferredFruitHarvestRoute.Direct
                && handled
                && stockBefore.IsSuccess && stockAfter.IsSuccess
                && stockAfter.Value == stockBefore.Value + 1
                && remainingAfter == remainingBefore - 1
                && runtime.PendingCount == 0;
            _hooks.Check(passed,
                "sans runtime, le fruit valide conserve la récolte directe legacy");
        }
        catch (Exception exception)
        {
            _hooks.Check(false, $"le contrôle du fallback legacy a échoué : {exception.Message}");
        }
        finally
        {
            _activityRuntime = runtime;
        }
        return passed;
    }

    private bool CheckMissingJobDoesNotUseDirectHarvest(EntityId node)
    {
        var store = _store!;
        var occupation = store.Get<Occupation>(_habitant);
        if (occupation.IsFailure)
        {
            _hooks.Check(false, $"le métier initial doit être lisible ({occupation.Error?.Code})");
            return false;
        }
        var removed = store.RemoveComponent<Occupation>(_habitant);
        if (removed.IsFailure)
        {
            _hooks.Check(false, $"le métier de test doit être retiré ({removed.Error?.Code})");
            return false;
        }

        var passed = false;
        try
        {
            var stockBefore = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
            var remainingBefore = Harvesting.Remaining(store, node);
            var route = GetDeferredFruitHarvestRoute(node);
            var handled = TryHarvest();
            var stockAfter = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
            var remainingAfter = Harvesting.Remaining(store, node);
            passed = route == DeferredFruitHarvestRoute.Refused
                && handled
                && stockBefore.IsSuccess && stockAfter.IsSuccess
                && stockAfter.Value == stockBefore.Value
                && remainingAfter == remainingBefore
                && _activityRuntime!.PendingCount == 0;
            _hooks.Check(passed,
                "sans métier dans une session moderne, E doit refuser sans récolte directe");
        }
        catch (Exception exception)
        {
            _hooks.Check(false, $"le contrôle sans métier a échoué : {exception.Message}");
        }
        finally
        {
            var restored = store.Set(_habitant, occupation.Value);
            if (restored.IsFailure)
            {
                _hooks.Check(false, $"restauration du métier de test refusée ({restored.Error?.Code})");
                passed = false;
            }
        }
        return passed;
    }

    private bool CheckSchedulingFailureDoesNotUseDirectHarvest(EntityId node)
    {
        var store = _store!;
        var existing = store.Get<DeferredActivityEffectQueue>(_habitant);
        if (existing.IsSuccess || existing.Error?.Code != "entity.component_missing")
        {
            _hooks.Check(false, "le scénario d’échec de planification exige une file absente");
            return false;
        }

        // A null entry makes the persisted queue invalid. Schedule must refuse
        // it without writing the new effect or touching the resource directly.
        var invalidQueue = new DeferredActivityEffectQueue(
            ImmutableArray<DeferredActivityEffect>.Empty.Add(null!));
        var installed = store.Add(_habitant, invalidQueue);
        if (installed.IsFailure)
        {
            _hooks.Check(false, $"la file invalide de test doit être installée ({installed.Error?.Code})");
            return false;
        }

        var passed = false;
        try
        {
            var stockBefore = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
            var remainingBefore = Harvesting.Remaining(store, node);
            var route = GetDeferredFruitHarvestRoute(node);
            var handled = TryHarvest();
            var stockAfter = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
            var remainingAfter = Harvesting.Remaining(store, node);
            passed = route == DeferredFruitHarvestRoute.Deferred
                && handled
                && _noticeText == "Récolte impossible : activities.queue_invalid"
                && stockBefore.IsSuccess && stockAfter.IsSuccess
                && stockAfter.Value == stockBefore.Value
                && remainingAfter == remainingBefore;
            _hooks.Check(passed,
                "un échec de planification doit être refusé sans récolte directe");
        }
        catch (Exception exception)
        {
            _hooks.Check(false, $"le contrôle d’échec de planification a échoué : {exception.Message}");
        }
        finally
        {
            var removed = store.RemoveComponent<DeferredActivityEffectQueue>(_habitant);
            if (removed.IsFailure || _activityRuntime!.PendingCount != 0)
            {
                _hooks.Check(false, "la file invalide de test doit être retirée");
                passed = false;
            }
        }
        return passed;
    }

    /// <summary>
    /// A declared but incompatible fruit activity is a refusal, not permission
    /// to use the legacy direct write. The JSON is only changed in memory and
    /// the host catalog is restored before the real scheduling scenario begins.
    /// </summary>
    private bool CheckInvalidFruitActivityDoesNotUseDirectHarvest(EntityId node)
    {
        var originalCatalog = _catalog!;
        var store = _store!;
        try
        {
            using var file = Godot.FileAccess.Open(
                _contentDocumentPath, Godot.FileAccess.ModeFlags.Read);
            if (file is null)
            {
                _hooks.Check(false, "le catalogue de test invalide doit être lisible");
                return false;
            }

            var document = JsonNode.Parse(file.GetAsText()) as JsonObject;
            if (document?["contents"] is not JsonArray contents)
            {
                _hooks.Check(false, "le catalogue de test doit contenir ses entrées");
                return false;
            }

            JsonObject? activity = null;
            foreach (var entry in contents)
            {
                if (entry is JsonObject candidate
                    && candidate["id"]?.GetValue<string>() == _deferredActivityId.Value)
                {
                    activity = candidate;
                    break;
                }
            }
            if (activity?["parameters"] is not JsonObject parameters
                || parameters["action"] is not JsonObject action
                || action["value"] is null)
            {
                _hooks.Check(false, "l’activité fruit de test doit être modifiable en mémoire");
                return false;
            }

            // add_stock is valid content, but it is not the harvest contract
            // for this E route. This exercises the fallback guard without
            // relying on a malformed JSON document.
            action["value"] = "add_stock";
            var loaded = ContentCatalog.Load(document.ToJsonString());
            if (loaded.IsFailure)
            {
                _hooks.Check(false, $"le catalogue de test doit rester lisible ({loaded.Error?.Code})");
                return false;
            }
            _catalog = loaded.Value;

            var stockBefore = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
            var remainingBefore = Harvesting.Remaining(store, node);
            var route = GetDeferredFruitHarvestRoute(node);
            var handled = TryHarvest();
            var stockAfter = Stocks.Quantity(store, _habitant, _deferredActivityFruit);
            var remainingAfter = Harvesting.Remaining(store, node);
            var unchanged = route == DeferredFruitHarvestRoute.Refused
                && handled
                && stockBefore.IsSuccess && stockAfter.IsSuccess
                && stockAfter.Value == stockBefore.Value
                && remainingAfter == remainingBefore
                && _activityRuntime!.PendingCount == 0;
            _hooks.Check(unchanged,
                "une activité fruit invalide doit être refusée sans récolte directe ni file");
            return unchanged;
        }
        catch (Exception exception)
        {
            _hooks.Check(false, $"le contrôle d’activité fruit invalide a échoué : {exception.Message}");
            return false;
        }
        finally
        {
            _catalog = originalCatalog;
        }
    }

    private void FinishDeferredActivityTest()
    {
        _deferredActivityFinished = true;
        Log($"activité différée : {_hooks.Summary()}");
        GetTree().Quit(_hooks.Passed ? 0 : 1);
    }
}
