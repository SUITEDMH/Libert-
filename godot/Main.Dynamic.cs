using Godot;
using Libert.Core.Identity;

namespace Libert.Host;

public partial class Main
{
    private string? _dynamicRegionSignature;
    private bool _dynamicViewsReady;
    private bool _dynamicTransitionDeferred;
    private bool _dynamicTransitionBudgetExceeded;

    /// <summary>
    /// Applies the region projection outside a tick and refreshes only the views
    /// whose loaded set changed. The scheduler also calls Update at tick start;
    /// this method covers keyboard movement between two ticks.
    /// </summary>
    private void SynchronizeDynamicRegions()
    {
        if (_dynamicRegions is null)
            return;

        var updated = _dynamicRegions.Update();
        if (updated.IsFailure)
            throw new InvalidOperationException(
                $"Projection dynamique refusée : {updated.Error?.Code}"
                + $" - {updated.Error?.Message}");

        if (updated.Value.SupersededPendingTransition)
            Log("transition dynamique reportée remplacée par une nouvelle demande de focus");

        if (updated.Value.Deferred)
        {
            if (!_dynamicTransitionDeferred)
            {
                Log($"transition dynamique reportée : {updated.Value.PendingLoadedEntities} chargement(s), "
                    + $"{updated.Value.PendingUnloadedEntities} déchargement(s), "
                    + $"durée={updated.Value.Duration.TotalMilliseconds:F3} ms, "
                    + $"budget dépassé={updated.Value.BudgetExceeded}");
            }
            _dynamicTransitionDeferred = true;
        }
        else
        {
            if (_dynamicTransitionDeferred && !updated.Value.SupersededPendingTransition)
                Log("transition dynamique reportée appliquée atomiquement");
            if (updated.Value.BudgetExceeded && !_dynamicTransitionBudgetExceeded)
            {
                Log($"transition dynamique au-dessus du budget mesuré : "
                    + $"{updated.Value.Duration.TotalMilliseconds:F3} ms");
            }
            _dynamicTransitionDeferred = false;
        }
        _dynamicTransitionBudgetExceeded = updated.Value.BudgetExceeded;

        var signature = string.Join(",", updated.Value.ActiveRegions
            .Select(id => id.Value.ToString("D")));
        var projectionChanged = updated.Value.LoadedEntities > 0
            || updated.Value.UnloadedEntities > 0
            || signature != _dynamicRegionSignature;
        _dynamicRegionSignature = signature;
        if (!projectionChanged && _dynamicViewsReady)
            return;

        RefreshDynamicViews();
        _dynamicViewsReady = true;
        Log($"chargement dynamique : {updated.Value.ActiveEntities} entité(s) active(s), "
            + $"{updated.Value.ArchivedEntities} archivée(s), "
            + $"{updated.Value.ActiveRegions.Count} région(s) active(s), "
            + $"durée={updated.Value.Duration.TotalMilliseconds:F3} ms");
    }

    private void RefreshDynamicViews()
    {
        if (_store is null)
            return;

        DrawMap();
        UpdateNpcVisuals();
        UpdateBushVisuals();
        UpdateStoneState();
        if (_room is not null)
            Hide2D();
    }
}
