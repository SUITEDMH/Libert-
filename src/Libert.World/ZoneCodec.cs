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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The zone is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasOnlyProperties(root,
                    ["name", "minX", "minY", "maxX", "maxY", "parent",
                        "blocksMovement", "terrain", "worldUnitsPerCell"]))
                return Invalid("The zone contains an unknown or duplicate field.");

            if (!ComponentCodecJson.TryGetString(root, "name", out var name)
                || string.IsNullOrWhiteSpace(name))
                return Invalid("A zone needs a non-empty name.");
            if (!ComponentCodecJson.TryGetInt64(root, "minX", out var minX)
                || !ComponentCodecJson.TryGetInt64(root, "minY", out var minY)
                || !ComponentCodecJson.TryGetInt64(root, "maxX", out var maxX)
                || !ComponentCodecJson.TryGetInt64(root, "maxY", out var maxY))
                return Invalid("A zone needs four integer bounds.");
            var bounds = new ZoneBounds(minX, minY, maxX, maxY);
            if (!bounds.IsValid)
                return Invalid(
                    "Zone bounds must have a minimum that is not past the maximum.");

            if (!root.TryGetProperty("parent", out var parentElement))
                return Invalid("The zone needs a parent reference.");
            EntityId? parent = null;
            if (parentElement.ValueKind == JsonValueKind.String)
            {
                if (!Guid.TryParse(parentElement.GetString(), out var parentGuid)
                    || parentGuid == Guid.Empty)
                    return Invalid("The zone parent must be a valid id.");
                parent = new EntityId(parentGuid);
            }
            else if (parentElement.ValueKind != JsonValueKind.Null)
            {
                return Invalid("The zone parent must be an id or null.");
            }

            // These three fields are optional in legacy saves. As before,
            // an explicit null collision flag or terrain means "not supplied";
            // an explicitly supplied scale must always be a valid number.
            var blocksMovement = false;
            if (root.TryGetProperty("blocksMovement", out var blocksElement)
                && blocksElement.ValueKind != JsonValueKind.Null)
            {
                if (blocksElement.ValueKind != JsonValueKind.True
                    && blocksElement.ValueKind != JsonValueKind.False)
                    return Invalid("The zone collision flag must be a boolean.");
                blocksMovement = blocksElement.GetBoolean();
            }

            var terrain = TerrainKind.Plain;
            if (root.TryGetProperty("terrain", out var terrainElement)
                && terrainElement.ValueKind != JsonValueKind.Null)
            {
                if (terrainElement.ValueKind != JsonValueKind.String
                    || terrainElement.GetString() is not { } terrainText
                    || !Enum.TryParse<TerrainKind>(terrainText, ignoreCase: true, out terrain)
                    || !Enum.IsDefined(terrain))
                    return Invalid("The zone terrain is not one this build knows.");
            }

            var scale = ZoneScale.Identity;
            if (root.TryGetProperty("worldUnitsPerCell", out var scaleElement))
            {
                decimal worldUnitsPerCell;
                if (scaleElement.ValueKind != JsonValueKind.Number
                    || !scaleElement.TryGetDecimal(out worldUnitsPerCell))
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
    }

    private static Result<Zone> Invalid(string message)
        => Result<Zone>.Failure(new Error(
            "world.zone_invalid", message, ErrorSeverity.Error));
}
