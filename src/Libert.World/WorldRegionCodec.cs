using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Serialization contract of <see cref="WorldRegion"/> under the stable key
/// "world.region". Membership contains entity ids only; the codec never
/// recreates a zone while restoring a region.
/// </summary>
public sealed class WorldRegionCodec : IComponentCodec<WorldRegion>
{
    public ContentId Key { get; } = ContentId.Parse("world.region");

    public string Write(WorldRegion component)
    {
        if (string.IsNullOrWhiteSpace(component.Name))
            throw new InvalidOperationException("A region needs a non-empty name.");
        if (!component.Bounds.IsValid)
            throw new InvalidOperationException("Region bounds are invalid.");
        if (component.Parent is { } parent && parent.IsEmpty)
            throw new InvalidOperationException(
                "A region parent must be a valid id or absent.");
        if (component.Zones.IsDefault)
            throw new InvalidOperationException("Region zones must be initialized.");
        if (!component.Simulation.IsValid)
            throw new InvalidOperationException(
                "A region simulation cursor cannot be negative.");

        var seen = new HashSet<EntityId>();
        var zones = new JsonArray();
        foreach (var zone in component.Zones)
        {
            if (zone.IsEmpty || !seen.Add(zone))
                throw new InvalidOperationException(
                    "Region zones must be valid, unique entity ids.");
            zones.Add(JsonValue.Create(zone.Value.ToString("D")));
        }

        return new JsonObject
        {
            ["name"] = component.Name,
            ["minX"] = component.Bounds.MinX,
            ["minY"] = component.Bounds.MinY,
            ["maxX"] = component.Bounds.MaxX,
            ["maxY"] = component.Bounds.MaxY,
            ["parent"] = component.Parent?.Value.ToString("D"),
            ["zones"] = zones,
            ["simulation"] = new JsonObject
            {
                ["lastCompletedInstantTicks"] =
                    component.Simulation.LastCompletedInstant.Ticks,
                ["randomState"] = component.Simulation.RandomState
            }
        }.ToJsonString();
    }

    public Result<WorldRegion> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The region is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root,
                    ["name", "minX", "minY", "maxX", "maxY", "parent", "zones", "simulation"]))
                return Invalid("The region fields are required and unique.");

            if (!ComponentCodecJson.TryGetString(root, "name", out var name)
                || string.IsNullOrWhiteSpace(name))
                return Invalid("A region needs a non-empty name.");
            if (!ComponentCodecJson.TryGetInt64(root, "minX", out var minX)
                || !ComponentCodecJson.TryGetInt64(root, "minY", out var minY)
                || !ComponentCodecJson.TryGetInt64(root, "maxX", out var maxX)
                || !ComponentCodecJson.TryGetInt64(root, "maxY", out var maxY))
                return Invalid("A region needs four integer bounds.");
            var bounds = new ZoneBounds(minX, minY, maxX, maxY);
            if (!bounds.IsValid)
                return Invalid("Region bounds are invalid.");

            root.TryGetProperty("parent", out var parentElement);
            EntityId? parent = null;
            if (parentElement.ValueKind == JsonValueKind.String)
            {
                if (!Guid.TryParse(parentElement.GetString(), out var parentGuid)
                    || parentGuid == Guid.Empty)
                    return Invalid("The region parent must be a valid id.");
                parent = new EntityId(parentGuid);
            }
            else if (parentElement.ValueKind != JsonValueKind.Null)
            {
                return Invalid("The region parent must be an id or null.");
            }

            root.TryGetProperty("zones", out var zonesElement);
            if (zonesElement.ValueKind != JsonValueKind.Array)
                return Invalid("The region needs a zones array.");
            var zones = ImmutableArray.CreateBuilder<EntityId>(zonesElement.GetArrayLength());
            var seenZones = new HashSet<EntityId>(zonesElement.GetArrayLength());
            foreach (var zoneElement in zonesElement.EnumerateArray())
            {
                Guid zoneGuid;
                if (zoneElement.ValueKind != JsonValueKind.String
                    || !Guid.TryParse(zoneElement.GetString(), out zoneGuid)
                    || zoneGuid == Guid.Empty)
                    return Invalid("Every region zone must be a valid entity id.");
                var zone = new EntityId(zoneGuid);
                if (!seenZones.Add(zone))
                    return Invalid("A region cannot contain the same zone twice.");
                zones.Add(zone);
            }

            root.TryGetProperty("simulation", out var simulationElement);
            long lastCompletedTicks = 0;
            long randomState = 0;
            if (!ComponentCodecJson.HasClosedProperties(simulationElement,
                    ["lastCompletedInstantTicks", "randomState"])
                || !ComponentCodecJson.TryGetInt64(simulationElement,
                    "lastCompletedInstantTicks", out lastCompletedTicks)
                || !ComponentCodecJson.TryGetInt64(simulationElement,
                    "randomState", out randomState)
                || lastCompletedTicks < 0)
                return Invalid("The region simulation state is invalid.");

            return Result<WorldRegion>.Success(new WorldRegion(
                name.Trim(), bounds, parent)
            {
                Zones = zones.ToImmutable(),
                Simulation = new RegionSimulationState(
                    new Core.Time.SimulationInstant(lastCompletedTicks), randomState)
            });
        }
    }

    private static Result<WorldRegion> Invalid(string message)
        => Result<WorldRegion>.Failure(new Error(
            "world.region_invalid", message, ErrorSeverity.Error));
}
