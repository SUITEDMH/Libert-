using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Serialization contract of <see cref="Zone"/> under the stable key
/// "world.zone". The reader re-checks the per-zone rules — non-empty name,
/// valid bounds, well-formed parent reference. Cross-zone rules (containment,
/// overlap) were enforced when the zone was created and cannot be re-derived
/// from one entity alone; a tampered save can therefore carry inconsistent
/// zones, which the queries then report as <c>world.broken_hierarchy</c>.
/// </summary>
public sealed class ZoneCodec : IComponentCodec<Zone>
{
    public ContentId Key { get; } = ContentId.Parse("world.zone");

    public string Write(Zone component)
    {
        if (string.IsNullOrWhiteSpace(component.Name))
            throw new InvalidOperationException("A zone needs a non-empty name.");
        if (!component.Bounds.IsValid)
            throw new InvalidOperationException(
                "Zone bounds must have a minimum that is not past the maximum.");
        if (component.Parent is { } parent && parent.IsEmpty)
            throw new InvalidOperationException(
                "A zone parent must be a valid id or absent.");
        if (component.Scale is null
            || component.Scale.WorldUnitsPerCell <= 0)
            throw new InvalidOperationException(
                "A zone scale must be strictly positive and finite.");

        return new JsonObject
        {
            ["name"] = component.Name,
            ["minX"] = component.Bounds.MinX,
            ["minY"] = component.Bounds.MinY,
            ["maxX"] = component.Bounds.MaxX,
            ["maxY"] = component.Bounds.MaxY,
            ["parent"] = component.Parent?.Value.ToString("D"),
            ["blocksMovement"] = component.BlocksMovement,
            ["terrain"] = component.Terrain.ToString(),
            ["worldUnitsPerCell"] = JsonValue.Create(
                component.Scale.WorldUnitsPerCell)
        }.ToJsonString();
    }

    public Result<Zone> Read(string json)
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
            return Invalid("The zone must be a JSON object.");
        if (obj["name"] is not JsonValue nameValue
            || !nameValue.TryGetValue<string>(out var name)
            || string.IsNullOrWhiteSpace(name))
            return Invalid("A zone needs a non-empty name.");
        if (!TryReadLong(obj, "minX", out var minX)
            || !TryReadLong(obj, "minY", out var minY)
            || !TryReadLong(obj, "maxX", out var maxX)
            || !TryReadLong(obj, "maxY", out var maxY))
            return Invalid("A zone needs four integer bounds.");
        var bounds = new ZoneBounds(minX, minY, maxX, maxY);
        if (!bounds.IsValid)
            return Invalid(
                "Zone bounds must have a minimum that is not past the maximum.");

        if (!obj.ContainsKey("parent"))
            return Invalid("The zone needs a parent reference.");
        EntityId? parent = null;
        var parentNode = obj["parent"];
        var parentKind = parentNode?.GetValueKind() ?? JsonValueKind.Null;
        if (parentKind == JsonValueKind.String)
        {
            var parentText = parentNode!.GetValue<string>();
            if (!Guid.TryParse(parentText, out var parentGuid)
                || parentGuid == Guid.Empty)
                return Invalid("The zone parent must be a valid id.");
            parent = new EntityId(parentGuid);
        }
        else if (parentKind != JsonValueKind.Null)
        {
            return Invalid("The zone parent must be an id or null.");
        }

        // The collision flag is optional: saves written before it existed
        // read as walkable zones instead of failing.
        var blocksMovement = false;
        if (obj["blocksMovement"] is { } blocksNode)
        {
            if (blocksNode is not JsonValue blocksValue
                || !blocksValue.TryGetValue<bool>(out var parsedBlocks))
                return Invalid("The zone collision flag must be a boolean.");
            blocksMovement = parsedBlocks;
        }

        // The terrain is optional too: an older save reads as plain ground rather
        // than failing, like the collision flag before it. A name this build does
        // not know is refused, because guessing what water is would be worse.
        var terrain = TerrainKind.Plain;
        if (obj["terrain"] is { } terrainNode)
        {
            if (terrainNode is not JsonValue terrainValue
                || !terrainValue.TryGetValue<string>(out var terrainText)
                || !Enum.TryParse<TerrainKind>(terrainText, ignoreCase: true, out terrain)
                || !Enum.IsDefined(terrain))
                return Invalid("The zone terrain is not one this build knows.");
        }

        // The scale is optional for compatibility with older captures. An
        // explicitly present null or malformed value is refused, not confused
        // with an absent field. The legacy identity is written on the next save.
        var scale = ZoneScale.Identity;
        if (obj.TryGetPropertyValue("worldUnitsPerCell", out var scaleNode))
        {
            if (scaleNode is not JsonValue scaleValue
                || !scaleValue.TryGetValue<decimal>(out var worldUnitsPerCell))
                return Invalid("The zone scale must be a number.");

            var createdScale = ZoneScale.Create(worldUnitsPerCell);
            if (createdScale.IsFailure)
                return Invalid("The zone scale must be strictly positive and finite.");
            scale = createdScale.Value;
        }

        return Result<Zone>.Success(
            new Zone(name.Trim(), bounds, parent, blocksMovement, terrain)
            {
                Scale = scale
            });
    }

    private static bool TryReadLong(
        JsonObject obj, string field, out long value)
    {
        value = 0;
        return obj[field] is JsonValue node
            && node.TryGetValue<long>(out value);
    }

    private static Result<Zone> Invalid(string message)
        => Result<Zone>.Failure(new Error(
            "world.zone_invalid", message, ErrorSeverity.Error));
}
