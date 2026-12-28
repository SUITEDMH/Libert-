using Libert.Composition;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Simulation.Entities;
using Libert.World;

namespace Libert.Host;

public partial class Main
{
    /// <summary>
    /// Host-side proof for the selective region restore. The source is the real
    /// world held by the running host; the target is an isolated store with one
    /// unrelated entity. Nothing is written to the player's save database.
    /// Null means that this world has no region and the proof is not applicable.
    /// </summary>
    private List<string>? CheckRegionRestoreInHost(EntityStore sourceStore)
    {
        var regionId = sourceStore.With<WorldRegion>().FirstOrDefault();
        if (regionId.IsEmpty)
        {
            Log("restauration-région : aucune région, preuve non applicable");
            return null;
        }

        var sourceRegion = sourceStore.Get<WorldRegion>(regionId);
        if (sourceRegion.IsFailure)
            return [$"région source illisible : {sourceRegion.Error?.Code}"];

        try
        {
            var sourceSystem = new EntityStoreSystem(sourceStore, SessionCodecs.Build());
            var json = sourceSystem.CaptureState();
            if (json is null)
                return ["la capture source du store hôte est vide"];

            var targetStore = new EntityStore();
            var sentinel = targetStore.Create().Value;
            var sentinelPosition = new WorldPosition(500, 500);
            var placed = targetStore.Set(sentinel, new Location(sentinelPosition));
            if (placed.IsFailure)
                return [$"entité sans rapport impossible à préparer : {placed.Error?.Code}"];

            var targetSystem = new EntityStoreSystem(targetStore, SessionCodecs.Build());
            var restored = WorldRegionRestore.RestoreRegion(targetSystem, json, regionId);
            if (restored.IsFailure)
                return [$"restauration partielle refusée : {restored.Error?.Code}"
                    + $" - {restored.Error?.Message}"];

            var problems = new List<string>();
            if (!targetStore.Contains(regionId))
                problems.Add("la région restaurée a perdu son identifiant");
            else
            {
                var targetRegion = targetStore.Get<WorldRegion>(regionId);
                if (targetRegion.IsFailure)
                    problems.Add("le composant WorldRegion est absent après restauration");
                else
                {
                    if (targetRegion.Value.Simulation != sourceRegion.Value.Simulation)
                        problems.Add("l'état de simulation de la région diffère");
                    if (sourceRegion.Value.Zones.IsDefault || targetRegion.Value.Zones.IsDefault)
                    {
                        problems.Add("la liste des zones de la région n'est pas initialisée");
                    }
                    else
                    {
                        var expectedZones = sourceRegion.Value.Zones.ToHashSet();
                        foreach (var zoneId in expectedZones)
                        {
                            if (!targetStore.Get<Zone>(zoneId).IsSuccess)
                                problems.Add($"zone '{zoneId}' absente ou recréée sous un autre id");
                        }
                        var restoredZoneCount = targetStore.With<Zone>()
                            .Count(expectedZones.Contains);
                        if (restoredZoneCount != expectedZones.Count)
                            problems.Add("le nombre de zones de la région diffère après restauration");
                    }
                }
            }

            var sentinelLocation = targetStore.Get<Location>(sentinel);
            if (!targetStore.Contains(sentinel) || sentinelLocation.IsFailure
                || sentinelLocation.Value.Position != sentinelPosition)
                problems.Add("l'entité sans rapport du store hôte a été modifiée");

            if (problems.Count == 0)
                Log($"restauration-région : {sourceRegion.Value.Zones.Length} zone(s) restaurée(s), "
                    + "identifiants conservés et entité sans rapport préservée");
            return problems;
        }
        catch (Exception exception)
        {
            return [$"restauration partielle hôte impossible : {exception.Message}"];
        }
    }
}
