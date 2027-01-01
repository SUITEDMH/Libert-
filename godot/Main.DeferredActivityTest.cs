using Godot;
using Libert.Characters;
using Libert.Composition;
using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Economy;
using Libert.World;

namespace Libert.Host;

/// <summary>
/// Headless proof for the J06 vertical slice "ramasser". The hook schedules the
/// real prehistoric fruit activity and lets the registered simulation runtime
/// apply it; it never calls the direct E gathering path.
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

        // This is the only activity request made by the hook. E remains on its
        // existing TryInteract -> TryHarvest -> Harvesting.Take path.
        var scheduled = ScheduleActivity(activityId, node);
        if (scheduled.IsFailure)
        {
            _hooks.Check(false, $"planifier {activityId} doit réussir "
                + $"({scheduled.Error?.Code})");
            FinishDeferredActivityTest();
            return;
        }

        _deferredActivityScheduled = true;
        _deferredActivityScheduledTick = tick;
        _deferredActivityDueAt = scheduled.Value.DueAt.Ticks;

        _hooks.Check(scheduled.Value.EffectId == ActivityRuntime.HarvestEffectId,
            "la demande doit produire l’effet activity.harvest");
        _hooks.Check(scheduled.Value.Context.Definition.Id == activityId
                && scheduled.Value.Context.Target == node,
            "la demande doit conserver l’activité et le gisement cibles");
        _hooks.Check(scheduled.Value.DueAt.Ticks
                == scheduled.Value.Context.Instant.Ticks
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

    private void FinishDeferredActivityTest()
    {
        _deferredActivityFinished = true;
        GetTree().Quit(_hooks.Passed ? 0 : 1);
    }
}
