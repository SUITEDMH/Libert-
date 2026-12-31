using Libert.Content;
using Libert.Core.Entities;
using Libert.Core.Results;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Composition;

/// <summary>
/// Materializes a fresh content world through the region-restore contract.
/// The source store is only a construction buffer. A staging store receives the
/// complete candidate world, and the real target receives the missing entities
/// in one atomic <see cref="EntityStoreSystem.RestoreSelected"/> call.
/// </summary>
public static class WorldContentRegionLoader
{
    /// <summary>
    /// Materializes a world without replacing the session's unrelated entities.
    /// A target that already contains world or definition-stamped entities keeps
    /// the original factory path, which owns its reuse and conflict checks.
    /// </summary>
    public static Result<MaterializedWorld> MaterializeFresh(
        EntityStore targetStore,
        WorldContentDefinitions? world,
        int definitionVersion = 1)
    {
        ArgumentNullException.ThrowIfNull(targetStore);

        if (world is null || world.Regions.Length == 0
            || NeedsOriginalFactory(targetStore))
            return WorldContentFactory.Materialize(targetStore, world, definitionVersion);

        var codecs = SessionCodecs.Build();
        var targetSystem = new EntityStoreSystem(targetStore, codecs);
        var beforeResult = CaptureJson(targetSystem);
        if (beforeResult.IsFailure)
            return Result<MaterializedWorld>.Failure(beforeResult.Error!);
        var before = beforeResult.Value;

        // Work on a detached copy until every region has passed validation.
        // The real target is touched only by the final RestoreSelected call.
        var staging = new EntityStore();
        var stagingSystem = new EntityStoreSystem(staging, codecs);
        if (before is not null)
        {
            var cloned = stagingSystem.RestoreState(before);
            if (cloned.IsFailure)
                return Result<MaterializedWorld>.Failure(cloned.Error!);
        }

        var source = new EntityStore();
        var materialized = WorldContentFactory.Materialize(source, world, definitionVersion);
        if (materialized.IsFailure)
            return Result<MaterializedWorld>.Failure(materialized.Error!);

        var sourceCaptureResult = CaptureJson(new EntityStoreSystem(source, codecs));
        if (sourceCaptureResult.IsFailure)
            return Result<MaterializedWorld>.Failure(sourceCaptureResult.Error!);
        var sourceCapture = sourceCaptureResult.Value;
        if (sourceCapture is null)
            return Failure("entity.restore_invalid_state",
                "A fresh world with regions produced an empty source capture.");

        foreach (var regionId in source.With<WorldRegion>())
        {
            var restored = WorldRegionRestore.RestoreRegion(
                stagingSystem, sourceCapture, regionId);
            if (restored.IsFailure)
                return Result<MaterializedWorld>.Failure(restored.Error!);
        }

        var candidateResult = CaptureJson(stagingSystem);
        if (candidateResult.IsFailure)
            return Result<MaterializedWorld>.Failure(candidateResult.Error!);
        var candidateJson = candidateResult.Value;
        if (candidateJson is null)
            return Failure("entity.restore_invalid_state",
                "The staged world capture is empty.");

        var candidate = targetSystem.ReadCapturedState(candidateJson);
        if (candidate.IsFailure)
            return Result<MaterializedWorld>.Failure(candidate.Error!);

        // The candidate contains the original target entities plus the new world
        // entities. Selecting all of them lets RestoreSelected reuse identical
        // existing entities and insert every missing one in one transaction.
        var candidateIds = candidate.Value.Entities
            .Select(entity => entity.Info.Id)
            .ToArray();
        var applied = targetSystem.RestoreSelected(candidate.Value, candidateIds);
        if (applied.IsFailure)
            return Result<MaterializedWorld>.Failure(applied.Error!);

        return materialized;
    }

    private static Result<string?> CaptureJson(EntityStoreSystem system)
    {
        var captured = system.CaptureDecodedState();
        if (captured.IsFailure)
            return Result<string?>.Failure(captured.Error!);
        if (captured.Value.Entities.Count == 0)
            return Result<string?>.Success(null);

        var ids = captured.Value.Entities
            .Select(entity => entity.Info.Id)
            .ToArray();
        var encoded = system.EncodeSelectedState(captured.Value, ids);
        return encoded.IsFailure
            ? Result<string?>.Failure(encoded.Error!)
            : Result<string?>.Success(encoded.Value);
    }

    private static bool NeedsOriginalFactory(EntityStore store)
    {
        if (store.With<Zone>().Length != 0 || store.With<WorldRegion>().Length != 0)
            return true;

        // A defined entity may be a zone/region with missing or conflicting
        // components. Keep the factory's explicit reuse checks in that case.
        foreach (var id in store.All())
        {
            var info = store.GetEntity(id);
            if (info.IsFailure || info.Value.DefinitionId is not null)
                return true;
        }
        return false;
    }

    private static Result<MaterializedWorld> Failure(string code, string message)
        => Result<MaterializedWorld>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
