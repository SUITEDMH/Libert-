using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Threading;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition;

/// <summary>The immutable inputs of one detached region-preparation request.</summary>
internal sealed record DynamicRegionPreparationRequest(
    long Generation,
    object? RawArchive,
    long ArchiveVersion,
    long ActiveVersion,
    EntityId? FocusId,
    WorldPosition? FocusPoint,
    long RadiusCells,
    bool IncludeFocusLocation,
    int EntityCount);

/// <summary>
/// A prepared projection detached from both live stores. The capture contains
/// immutable component values and worker-owned codec entries; the JSON is an
/// additional detached representation useful for validating the prepare path.
/// </summary>
internal sealed record DynamicRegionPreparedUpdate(
    DynamicRegionPreparationRequest Request,
    CapturedEntityStoreState Capture,
    IReadOnlyList<EntityId> DesiredEntityIds,
    IReadOnlyList<EntityId> DesiredRegionIds,
    string SelectedJson);

/// <summary>Owns the bounded pool used by one dynamic region streamer.</summary>
internal sealed class DynamicRegionPreparationService
{
    private readonly Func<ComponentCodecRegistry> _codecFactory;
    private readonly BoundedBackgroundWorkerPool _pool;
    private readonly int _maxEntitiesPerPreparation;

    public DynamicRegionPreparationService(DynamicRegionAsyncOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _codecFactory = options.CodecFactory;
        _maxEntitiesPerPreparation = options.MaxEntitiesPerPreparation;
        _pool = new BoundedBackgroundWorkerPool(
            options.WorkerCount, options.MaxQueuedItems);
    }

    public Result<BackgroundWork<Result<DynamicRegionPreparedUpdate>>> Enqueue(
        DynamicRegionPreparationRequest request)
    {
        if (request.EntityCount < 0 || request.EntityCount > _maxEntitiesPerPreparation)
        {
            return Result<BackgroundWork<Result<DynamicRegionPreparedUpdate>>>.Failure(
                new Error(
                    "world.dynamic_preparation_too_large",
                    "The archive exceeds the bounded preparation size.",
                    ErrorSeverity.Warning));
        }

        return _pool.Enqueue(
            token => Prepare(
                request, _codecFactory, _maxEntitiesPerPreparation, token),
            BackgroundWorkPriority.High);
    }

    public Task StopAsync() => _pool.StopAsync();

    private static Result<DynamicRegionPreparedUpdate> Prepare(
        DynamicRegionPreparationRequest request,
        Func<ComponentCodecRegistry> codecFactory,
        int maxEntitiesPerPreparation,
        CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var codecs = codecFactory()
                ?? throw new InvalidOperationException("The codec factory returned null.");
            var workerStore = new EntityStore();
            var workerSystem = new EntityStoreSystem(workerStore, codecs);

            // Encode and decode only in the worker-owned store. The raw capture
            // is the detached fast copy made under the session lock.
            var json = request.RawArchive is null
                ? null
                : workerSystem.EncodeState(request.RawArchive);
            if (json is not null)
            {
                var restored = workerSystem.RestoreState(json);
                if (restored.IsFailure)
                    return Result<DynamicRegionPreparedUpdate>.Failure(restored.Error!);
            }
            if (workerStore.Count > maxEntitiesPerPreparation)
            {
                return Result<DynamicRegionPreparedUpdate>.Failure(new Error(
                    "world.dynamic_preparation_too_large",
                    "The archive exceeds the bounded preparation size.",
                    ErrorSeverity.Warning));
            }
            cancellationToken.ThrowIfCancellationRequested();

            var captured = workerSystem.CaptureDecodedState();
            if (captured.IsFailure)
                return Result<DynamicRegionPreparedUpdate>.Failure(captured.Error!);

            var planned = DynamicRegionPlanner.Plan(
                workerStore, codecs, captured.Value, request.FocusId,
                request.FocusPoint, request.RadiusCells, request.IncludeFocusLocation);
            if (planned.IsFailure)
                return Result<DynamicRegionPreparedUpdate>.Failure(planned.Error!);
            cancellationToken.ThrowIfCancellationRequested();

            var desiredEntities = planned.Value.EntityIds.ToArray();
            var selected = workerSystem.EncodeSelectedState(
                captured.Value, desiredEntities);
            if (selected.IsFailure)
                return Result<DynamicRegionPreparedUpdate>.Failure(selected.Error!);
            cancellationToken.ThrowIfCancellationRequested();

            return Result<DynamicRegionPreparedUpdate>.Success(
                new DynamicRegionPreparedUpdate(
                    request,
                    Detach(captured.Value),
                    Array.AsReadOnly(desiredEntities),
                    Array.AsReadOnly(planned.Value.RegionIds.ToArray()),
                    selected.Value));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<DynamicRegionPreparedUpdate>.Failure(Error.FromException(
                "world.dynamic_preparation_failed",
                "The dynamic region preparation failed",
                ErrorSeverity.Error, exception));
        }
    }

    private static CapturedEntityStoreState Detach(CapturedEntityStoreState capture)
    {
        var entities = capture.Entities.Select(entity =>
        {
            var components = entity.Components.Select(component =>
                new CapturedComponentState(component.Codec, component.Value)).ToArray();
            return new CapturedEntityState(
                entity.Info, Array.AsReadOnly(components));
        }).ToArray();
        return new CapturedEntityStoreState(Array.AsReadOnly(entities));
    }
}
