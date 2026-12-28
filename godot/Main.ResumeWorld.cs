using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.World;

namespace Libert.Host;

public partial class Main
{
    /// <summary>
    /// Compares the logical world, including canonical positions. Entity ids
    /// are preserved by the capture, so a fresh store must contain the same
    /// world rather than a visually similar copy.
    /// </summary>
    private static List<string> CompareWorldState(
        EntityStore before, EntityStore after, EntityId camp)
    {
        var problems = new List<string>();
        CompareZones(before, after, problems);
        CompareRegions(before, after, problems);
        CompareLocations(before, after, problems);

        var originalCamp = before.Get<Zone>(camp);
        var restoredCamp = after.Get<Zone>(camp);
        if (originalCamp.IsFailure || restoredCamp.IsFailure)
            problems.Add("échelle du camp illisible après restauration");
        else if (originalCamp.Value.Scale != restoredCamp.Value.Scale)
            problems.Add("l'échelle du camp diffère après restauration");

        return problems;
    }

    private static void CompareZones(
        EntityStore before, EntityStore after, List<string> problems)
    {
        var beforeIds = before.With<Zone>();
        var afterIds = after.With<Zone>().ToHashSet();
        if (beforeIds.Length != afterIds.Count)
            problems.Add($"zones restaurées : {afterIds.Count} au lieu de {beforeIds.Length}");

        foreach (var id in beforeIds)
        {
            if (!afterIds.Contains(id))
            {
                problems.Add($"zone '{id}' absente après restauration");
                continue;
            }
            var original = before.Get<Zone>(id);
            var restored = after.Get<Zone>(id);
            if (original.IsFailure || restored.IsFailure)
            {
                problems.Add($"zone '{id}' illisible après restauration");
                continue;
            }
            if (!SameZone(original.Value, restored.Value))
                problems.Add($"zone '{id}' diffère après restauration");
            CompareDefinition(before, after, id, problems);
        }
        foreach (var id in afterIds)
        {
            if (!beforeIds.Contains(id))
                problems.Add($"zone '{id}' est apparue après restauration");
        }
    }

    private static bool SameZone(Zone left, Zone right)
        => left.Name == right.Name
            && left.Bounds == right.Bounds
            && left.Parent == right.Parent
            && left.BlocksMovement == right.BlocksMovement
            && left.Terrain == right.Terrain
            && left.Scale == right.Scale;

    private static void CompareRegions(
        EntityStore before, EntityStore after, List<string> problems)
    {
        var beforeIds = before.With<WorldRegion>();
        var afterIds = after.With<WorldRegion>().ToHashSet();
        if (beforeIds.Length != afterIds.Count)
            problems.Add($"régions restaurées : {afterIds.Count} au lieu de {beforeIds.Length}");

        foreach (var id in beforeIds)
        {
            if (!afterIds.Contains(id))
            {
                problems.Add($"région '{id}' absente après restauration");
                continue;
            }
            var original = before.Get<WorldRegion>(id);
            var restored = after.Get<WorldRegion>(id);
            if (original.IsFailure || restored.IsFailure)
            {
                problems.Add($"région '{id}' absente après restauration");
                continue;
            }
            if (original.Value.Name != restored.Value.Name
                || original.Value.Bounds != restored.Value.Bounds
                || original.Value.Parent != restored.Value.Parent
                || original.Value.Simulation != restored.Value.Simulation
                || original.Value.Zones.IsDefault
                || restored.Value.Zones.IsDefault
                || !original.Value.Zones.SequenceEqual(restored.Value.Zones))
                problems.Add($"région '{id}' diffère après restauration");
            CompareDefinition(before, after, id, problems);
        }
        foreach (var id in afterIds)
        {
            if (!beforeIds.Contains(id))
                problems.Add($"région '{id}' est apparue après restauration");
        }
    }

    private static void CompareLocations(
        EntityStore before, EntityStore after, List<string> problems)
    {
        var beforeIds = before.With<Location>();
        var afterIds = after.With<Location>().ToHashSet();
        if (beforeIds.Length != afterIds.Count)
            problems.Add($"positions restaurées : {afterIds.Count} au lieu de {beforeIds.Length}");

        foreach (var id in beforeIds)
        {
            if (!afterIds.Contains(id))
            {
                problems.Add($"position de '{id}' absente après restauration");
                continue;
            }
            var original = before.Get<Location>(id);
            var restored = after.Get<Location>(id);
            if (original.IsFailure || restored.IsFailure
                || original.Value.Position != restored.Value.Position)
                problems.Add($"position monde de '{id}' diffère après restauration");
        }
        foreach (var id in afterIds)
        {
            if (!beforeIds.Contains(id))
                problems.Add($"position monde de '{id}' est apparue après restauration");
        }
    }

    private static bool SameContentVersions(
        IReadOnlyDictionary<ContentId, int>? actual,
        IReadOnlyDictionary<ContentId, int> expected)
        => actual is not null
            && actual.Count == expected.Count
            && expected.All(pair => actual.TryGetValue(pair.Key, out var version)
                && version == pair.Value);

    private static void CompareDefinition(
        EntityStore before, EntityStore after, EntityId id, List<string> problems)
    {
        var original = before.GetEntity(id);
        var restored = after.GetEntity(id);
        if (original.IsFailure || restored.IsFailure
            || original.Value.DefinitionId != restored.Value.DefinitionId
            || original.Value.DefinitionVersion != restored.Value.DefinitionVersion)
            problems.Add($"identifiant ou version de définition de '{id}' diffère");
    }
}
