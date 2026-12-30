using System.Collections.Immutable;
using System.Text.Json;
using Libert.Characters;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;

namespace Libert.Content;

/// <summary>Reads the optional, version-1-compatible world content block.</summary>
internal static partial class WorldContentLoader
{
    public static Result<WorldContentDefinitions?> Load(
        JsonElement raw, ImmutableDictionary<ContentId, ContentEntry> existing)
    {
        if (raw.ValueKind == JsonValueKind.Undefined)
            return Result<WorldContentDefinitions?>.Success(null);
        if (EnsureObject(raw, "scales", "zones", "regions", "resources",
                "families", "player_family", "player_role") is { } rootError)
            return Fail(rootError);

        var scales = new List<WorldScaleDefinition>();
        var zones = new List<WorldZoneDefinition>();
        var regions = new List<WorldRegionDefinition>();
        var resources = new List<WorldResourceDefinition>();
        var families = new List<WorldFamilyDefinition>();
        var scaleById = new Dictionary<ContentId, WorldScaleDefinition>();
        var zoneById = new Dictionary<ContentId, WorldZoneDefinition>();
        var regionById = new Dictionary<ContentId, WorldRegionDefinition>();
        var resourceById = new Dictionary<ContentId, WorldResourceDefinition>();
        var familyById = new Dictionary<ContentId, WorldFamilyDefinition>();
        var allIds = new HashSet<ContentId>(existing.Keys);

        if (!raw.TryGetProperty("scales", out var rawScales))
            rawScales = default;
        if (ReadArray(rawScales, "scales", false, out var scaleElements) is { } arrayError)
            return Fail(arrayError);
        foreach (var element in scaleElements)
        {
            if (ReadScale(element, out var definition) is { } error)
                return Fail(error);
            if (!allIds.Add(definition!.Id))
                return Fail(Duplicate(definition.Id));
            scaleById.Add(definition.Id, definition);
            scales.Add(definition);
        }

        if (!raw.TryGetProperty("zones", out var rawZones))
            rawZones = default;
        if (ReadArray(rawZones, "zones", false, out var zoneElements) is { } zonesArrayError)
            return Fail(zonesArrayError);
        foreach (var element in zoneElements)
        {
            if (ReadZone(element, out var definition) is { } error)
                return Fail(error);
            if (!allIds.Add(definition!.Id))
                return Fail(Duplicate(definition.Id));
            zoneById.Add(definition.Id, definition);
            zones.Add(definition);
        }

        if (!raw.TryGetProperty("regions", out var rawRegions))
            rawRegions = default;
        if (ReadArray(rawRegions, "regions", false, out var regionElements) is { } regionsArrayError)
            return Fail(regionsArrayError);
        foreach (var element in regionElements)
        {
            if (ReadRegion(element, out var definition) is { } error)
                return Fail(error);
            if (!allIds.Add(definition!.Id))
                return Fail(Duplicate(definition.Id));
            regionById.Add(definition.Id, definition);
            regions.Add(definition);
        }

        if (!raw.TryGetProperty("resources", out var rawResources))
            rawResources = default;
        if (ReadArray(rawResources, "resources", false, out var resourceElements) is { } resourcesArrayError)
            return Fail(resourcesArrayError);
        foreach (var element in resourceElements)
        {
            if (ReadResource(element, out var definition) is { } error)
                return Fail(error);
            if (!allIds.Add(definition!.Id))
                return Fail(Duplicate(definition.Id));
            resourceById.Add(definition.Id, definition);
            resources.Add(definition);
        }

        if (!raw.TryGetProperty("families", out var rawFamilies))
            rawFamilies = default;
        if (ReadArray(rawFamilies, "families", false, out var familyElements) is { } familiesArrayError)
            return Fail(familiesArrayError);
        foreach (var element in familyElements)
        {
            if (ReadFamily(element, out var definition) is { } error)
                return Fail(error);
            if (!allIds.Add(definition!.Id) || !familyById.TryAdd(definition.Id, definition))
                return Fail(Duplicate(definition.Id));
            foreach (var member in definition.Members)
            {
                if (!allIds.Add(member.Id))
                    return Fail(Duplicate(member.Id));
            }
            families.Add(definition);
        }

        ContentId? playerFamily = null;
        if (ReadOptionalId(raw, "player_family", false, out playerFamily) is { } playerFamilyError)
            return Fail(playerFamilyError);
        FamilyRole? playerRole = null;
        if (ReadOptionalFamilyRole(raw, "player_role", out playerRole) is { } playerRoleError)
            return Fail(playerRoleError);
        if (ValidateSocialReferences(familyById, playerFamily, playerRole) is { } socialError)
            return Fail(socialError);

        var parents = new Dictionary<ContentId, ContentId?>();
        foreach (var zone in zones)
            parents.Add(zone.Id, zone.Parent);
        foreach (var region in regions)
            parents.Add(region.Id, region.Parent);
        if (FindParentCycle(parents) is { } cycle)
            return Fail(MakeError("content.cycle",
                $"World dependency cycle detected at '{cycle}'."));
        if (ValidateReferences(scaleById, zoneById, regionById) is { } referenceError)
            return Fail(referenceError);
        if (ValidateZoneGeometry(zoneById) is { } geometryError)
            return Fail(geometryError);
        if (ValidateResources(resourceById, regionById, existing) is { } resourceError)
            return Fail(resourceError);

        return Result<WorldContentDefinitions?>.Success(
            new WorldContentDefinitions(
                scales.ToImmutableArray(), zones.ToImmutableArray(),
                regions.ToImmutableArray())
            {
                Resources = resources.ToImmutableArray(),
                Families = families.ToImmutableArray(),
                PlayerFamily = playerFamily,
                PlayerRole = playerRole
            });
    }

    private static Error? ReadScale(
        JsonElement element, out WorldScaleDefinition? definition)
    {
        definition = null;
        if (EnsureObject(element, "id", "world_units_per_cell") is { } error)
            return error;
        if (ReadRequiredId(element, "id", out var id) is { } idError)
            return idError;
        if (!element.TryGetProperty("world_units_per_cell", out var rawScale))
            return MakeError("content.invalid_document",
                "A scale needs world_units_per_cell.");
        if (ReadParameter(rawScale, out var scale) is { } scaleError)
            return scaleError;
        definition = new WorldScaleDefinition(id, scale);
        return null;
    }

    private static Error? ReadZone(JsonElement element, out WorldZoneDefinition? definition)
    {
        definition = null;
        if (EnsureObject(element, "id", "name", "bounds", "parent", "scale",
                "blocks_movement", "terrain") is { } error)
            return error;
        if (ReadRequiredId(element, "id", out var id) is { } idError)
            return idError;
        if (ReadRequiredString(element, "name", out var name) is { } nameError)
            return nameError;
        if (!element.TryGetProperty("bounds", out var rawBounds))
            return MakeError("content.invalid_document", "A zone needs bounds.");
        if (ReadBounds(rawBounds, out var bounds) is { } boundsError)
            return boundsError;
        if (ReadOptionalId(element, "parent", true, out var parent) is { } parentError)
            return parentError;
        if (ReadOptionalId(element, "scale", false, out var scale) is { } scaleError)
            return scaleError;
        if (ReadOptionalBool(element, "blocks_movement", out var blocks) is { } boolError)
            return boolError;
        if (ReadTerrain(element, out var terrain) is { } terrainError)
            return terrainError;
        definition = new WorldZoneDefinition(
            id, name.Trim(), bounds, parent, scale, blocks, terrain);
        return null;
    }

    private static Error? ReadRegion(
        JsonElement element, out WorldRegionDefinition? definition)
    {
        definition = null;
        if (EnsureObject(element, "id", "name", "bounds", "parent", "zones",
                "initial_simulation") is { } error)
            return error;
        if (ReadRequiredId(element, "id", out var id) is { } idError)
            return idError;
        if (ReadRequiredString(element, "name", out var name) is { } nameError)
            return nameError;
        if (!element.TryGetProperty("bounds", out var rawBounds))
            return MakeError("content.invalid_document", "A region needs bounds.");
        if (ReadBounds(rawBounds, out var bounds) is { } boundsError)
            return boundsError;
        if (ReadOptionalId(element, "parent", true, out var parent) is { } parentError)
            return parentError;
        if (!element.TryGetProperty("zones", out var rawZones))
            return MakeError("content.invalid_document", "A region needs zones.");
        if (ReadArray(rawZones, "zones", true, out var zoneElements) is { } zonesError)
            return zonesError;
        var zoneIds = ImmutableArray.CreateBuilder<ContentId>();
        var seen = new HashSet<ContentId>();
        foreach (var zoneElement in zoneElements)
        {
            if (zoneElement.ValueKind != JsonValueKind.String
                || !ContentId.TryParse(zoneElement.GetString(), out var zoneId))
                return MakeError("content.invalid_id", "A region zone id is invalid.");
            if (!seen.Add(zoneId))
                return MakeError("content.duplicate_reference",
                    $"Region references zone '{zoneId}' twice.");
            zoneIds.Add(zoneId);
        }
        if (!element.TryGetProperty("initial_simulation", out var rawSimulation))
            rawSimulation = default;
        if (ReadSimulation(rawSimulation, out var simulation) is { } simulationError)
            return simulationError;
        definition = new WorldRegionDefinition(
            id, name.Trim(), bounds, parent, zoneIds.ToImmutable(), simulation);
        return null;
    }

    private static Error? ValidateReferences(
        IReadOnlyDictionary<ContentId, WorldScaleDefinition> scales,
        IReadOnlyDictionary<ContentId, WorldZoneDefinition> zones,
        IReadOnlyDictionary<ContentId, WorldRegionDefinition> regions)
    {
        foreach (var zone in zones.Values)
        {
            if (zone.Parent is { } parent)
            {
                if (!zones.TryGetValue(parent, out var parentZone))
                    return Missing(zone.Id, parent);
                if (!Contains(parentZone.Bounds, zone.Bounds)
                    || parentZone.Bounds == zone.Bounds)
                    return MakeError("content.incompatible_content",
                        $"Zone '{zone.Id}' is outside or equal to its parent.");
            }
            if (zone.Scale is { } scale && !scales.ContainsKey(scale))
                return Missing(zone.Id, scale);
        }

        var zoneOwners = new Dictionary<ContentId, ContentId>();
        foreach (var region in regions.Values)
        {
            if (region.Parent is { } parent)
            {
                if (!regions.TryGetValue(parent, out var parentRegion))
                    return Missing(region.Id, parent);
                if (!Contains(parentRegion.Bounds, region.Bounds)
                    || parentRegion.Bounds == region.Bounds)
                    return MakeError("content.incompatible_content",
                        $"Region '{region.Id}' is outside or equal to its parent.");
            }
            foreach (var zoneId in region.Zones)
            {
                if (!zones.TryGetValue(zoneId, out var zone))
                    return Missing(region.Id, zoneId);
                if (!Contains(region.Bounds, zone.Bounds))
                    return MakeError("content.incompatible_content",
                        $"Zone '{zoneId}' is outside region '{region.Id}'.");
                if (zoneOwners.TryGetValue(zoneId, out var owner))
                    return MakeError("content.incompatible_content",
                        $"Zone '{zoneId}' belongs to regions '{owner}' and '{region.Id}'.");
                zoneOwners.Add(zoneId, region.Id);
            }
        }
        return null;
    }

    private static Error? ValidateResources(
        IReadOnlyDictionary<ContentId, WorldResourceDefinition> resources,
        IReadOnlyDictionary<ContentId, WorldRegionDefinition> regions,
        IReadOnlyDictionary<ContentId, ContentEntry> existing)
    {
        foreach (var resource in resources.Values)
        {
            if (!existing.TryGetValue(resource.Item, out var item))
                return Missing(resource.Id, resource.Item);
            if (item.Category != ContentCategory.Item)
                return MakeError("content.incompatible_content",
                    $"Resource '{resource.Id}' must reference an item, not '{item.Category}'.");
            if (!regions.TryGetValue(resource.Region, out var region))
                return Missing(resource.Id, resource.Region);
            if (!region.Bounds.Contains(resource.Position))
                return MakeError("content.incompatible_content",
                    $"Resource '{resource.Id}' is outside region '{resource.Region}'.");
        }
        return null;
    }

    private static Error? ValidateZoneGeometry(
        IReadOnlyDictionary<ContentId, WorldZoneDefinition> zones)
    {
        var ids = zones.Keys.ToArray();
        for (var left = 0; left < ids.Length; left++)
        {
            for (var right = left + 1; right < ids.Length; right++)
            {
                var first = zones[ids[left]];
                var second = zones[ids[right]];
                if (!first.Bounds.Overlaps(second.Bounds)
                    || IsAncestor(first.Id, second.Id, zones)
                    || IsAncestor(second.Id, first.Id, zones))
                    continue;
                return MakeError("content.incompatible_content",
                    $"Zones '{first.Id}' and '{second.Id}' overlap outside their ancestry.");
            }
        }
        return null;
    }

    private static bool IsAncestor(
        ContentId ancestor,
        ContentId id,
        IReadOnlyDictionary<ContentId, WorldZoneDefinition> zones)
    {
        var seen = new HashSet<ContentId>();
        ContentId? cursor = zones[id].Parent;
        while (cursor is { } current && seen.Add(current))
        {
            if (current == ancestor)
                return true;
            if (!zones.TryGetValue(current, out var parent))
                return false;
            cursor = parent.Parent;
        }
        return false;
    }

    private static ContentId? FindParentCycle(
        IReadOnlyDictionary<ContentId, ContentId?> parents)
    {
        var settled = new HashSet<ContentId>();
        foreach (var start in parents.Keys)
        {
            if (settled.Contains(start))
                continue;
            var path = new HashSet<ContentId>();
            ContentId? cursor = start;
            while (cursor is { } current)
            {
                if (settled.Contains(current))
                    break;
                if (!path.Add(current))
                    return current;
                if (!parents.TryGetValue(current, out var next) || next is null)
                    break;
                cursor = next;
            }
            foreach (var id in path)
                settled.Add(id);
        }
        return null;
    }

}
