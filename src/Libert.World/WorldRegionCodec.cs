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
        JsonNode? node;
        try
        {
            using var document = JsonDocument.Parse(json,
                new JsonDocumentOptions { AllowDuplicateProperties = false });
            node = JsonNode.Parse(document.RootElement.GetRawText());
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentException or NotSupportedException)
        {
            return Invalid(exception.Message);
        }

        if (node is not JsonObject obj)
            return Invalid("A region must be a JSON object.");
        if (obj["name"] is not JsonValue nameValue
            || !nameValue.TryGetValue<string>(out var name)
            || string.IsNullOrWhiteSpace(name))
            return Invalid("A region needs a non-empty name.");
        if (!TryReadLong(obj, "minX", out var minX)
            || !TryReadLong(obj, "minY", out var minY)
            || !TryReadLong(obj, "maxX", out var maxX)
            || !TryReadLong(obj, "maxY", out var maxY))
            return Invalid("A region needs four integer bounds.");
        var bounds = new ZoneBounds(minX, minY, maxX, maxY);
        if (!bounds.IsValid)
            return Invalid("Region bounds are invalid.");

        if (!obj.ContainsKey("parent"))
            return Invalid("The region needs a parent reference.");
        EntityId? parent = null;
        var parentNode = obj["parent"];
        var parentKind = parentNode?.GetValueKind() ?? JsonValueKind.Null;
        if (parentKind == JsonValueKind.String)
        {
            var parentText = parentNode!.GetValue<string>();
            if (!Guid.TryParse(parentText, out var parentGuid)
                || parentGuid == Guid.Empty)
                return Invalid("The region parent must be a valid id.");
            parent = new EntityId(parentGuid);
        }
        else if (parentKind != JsonValueKind.Null)
        {
            return Invalid("The region parent must be an id or null.");
        }

        if (obj["zones"] is not JsonArray zoneArray)
            return Invalid("The region needs a zones array.");
        var zones = ImmutableArray.CreateBuilder<EntityId>();
        var seenZones = new HashSet<EntityId>();
        foreach (var zoneNode in zoneArray)
        {
            if (zoneNode is not JsonValue zoneValue
                || !zoneValue.TryGetValue<string>(out var zoneText)
                || !Guid.TryParse(zoneText, out var zoneGuid)
                || zoneGuid == Guid.Empty)
                return Invalid("Every region zone must be a valid entity id.");
            var zone = new EntityId(zoneGuid);
            if (!seenZones.Add(zone))
                return Invalid("A region cannot contain the same zone twice.");
            zones.Add(zone);
        }

        if (obj["simulation"] is not JsonObject simulation
            || !TryReadLong(simulation, "lastCompletedInstantTicks",
                out var lastCompletedTicks)
            || !TryReadLong(simulation, "randomState", out var randomState)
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

    private static bool TryReadLong(
        JsonObject obj, string field, out long value)
    {
        value = 0;
        return obj[field] is JsonValue node
            && node.TryGetValue<long>(out value);
    }

    private static Result<WorldRegion> Invalid(string message)
        => Result<WorldRegion>.Failure(new Error(
            "world.region_invalid", message, ErrorSeverity.Error));
}
