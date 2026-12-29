using System.Collections.Immutable;
using System.Text.Json;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.World;

namespace Libert.Content;

internal static partial class WorldContentLoader
{
    private static Error? ReadParameter(JsonElement raw, out ZoneScale scale)
    {
        scale = null!;
        if (EnsureObject(raw, "value", "min", "max") is { } error)
            return error;
        if (!ReadRequiredDecimal(raw, "value", out var value)
            || value <= 0)
            return MakeError("content.out_of_range",
                "world_units_per_cell must be a positive number.");
        decimal? min = null;
        decimal? max = null;
        if (raw.TryGetProperty("min", out var rawMin))
        {
            if (!ReadDecimal(rawMin, out var parsed))
                return MakeError("content.invalid_parameter", "Scale min is invalid.");
            min = parsed;
        }
        if (raw.TryGetProperty("max", out var rawMax))
        {
            if (!ReadDecimal(rawMax, out var parsed))
                return MakeError("content.invalid_parameter", "Scale max is invalid.");
            max = parsed;
        }
        if (min is { } low && max is { } high && low > high)
            return MakeError("content.out_of_range", "Scale min is above max.");
        if ((min is { } lower && value < lower)
            || (max is { } upper && value > upper))
            return MakeError("content.out_of_range",
                "world_units_per_cell is outside its declared bounds.");
        var created = ZoneScale.Create(value);
        if (created.IsFailure)
            return MakeError("content.out_of_range", "The scale is invalid.");
        scale = created.Value;
        return null;
    }

    private static Error? ReadBounds(JsonElement raw, out ZoneBounds bounds)
    {
        bounds = default;
        if (EnsureObject(raw, "min_x", "min_y", "max_x", "max_y") is { } error)
            return error;
        if (!ReadRequiredInt64(raw, "min_x", out var minX)
            || !ReadRequiredInt64(raw, "min_y", out var minY)
            || !ReadRequiredInt64(raw, "max_x", out var maxX)
            || !ReadRequiredInt64(raw, "max_y", out var maxY))
            return MakeError("content.invalid_document",
                "Bounds need four integer coordinates.");
        bounds = new ZoneBounds(minX, minY, maxX, maxY);
        return bounds.IsValid ? null : MakeError("content.out_of_range",
            "Bounds min cannot be past max.");
    }

    private static Error? ReadResource(
        JsonElement element, out WorldResourceDefinition? definition)
    {
        definition = null;
        if (EnsureObject(element, "id", "item", "region", "position",
                "quantity", "capacity") is { } error)
            return error;
        if (ReadRequiredId(element, "id", out var id) is { } idError)
            return idError;
        if (ReadRequiredId(element, "item", out var item) is { } itemError)
            return itemError;
        if (ReadRequiredId(element, "region", out var region) is { } regionError)
            return regionError;
        if (!element.TryGetProperty("position", out var rawPosition))
            return MakeError("content.invalid_document", "A resource needs a position.");
        if (ReadPosition(rawPosition, out var position) is { } positionError)
            return positionError;
        if (!ReadRequiredInt32(element, "quantity", out var quantity))
            return MakeError("content.invalid_document", "A resource needs an integer quantity.");

        var capacity = quantity;
        if (element.TryGetProperty("capacity", out _)
            && !ReadRequiredInt32(element, "capacity", out capacity))
            return MakeError("content.invalid_document", "A resource capacity must be an integer.");
        if (quantity <= 0 || quantity > WorldResourceDefinition.MaxQuantity
            || capacity <= 0 || capacity > WorldResourceDefinition.MaxQuantity
            || capacity < quantity)
            return MakeError("content.out_of_range",
                "Resource quantity and capacity must be positive, bounded, and capacity >= quantity.");

        definition = new WorldResourceDefinition(
            id, item, region, position, quantity, capacity);
        return null;
    }

    private static Error? ReadPosition(JsonElement raw, out WorldPosition position)
    {
        position = default;
        if (EnsureObject(raw, "x", "y") is { } error)
            return error;
        if (!ReadRequiredInt64(raw, "x", out var x)
            || !ReadRequiredInt64(raw, "y", out var y))
            return MakeError("content.invalid_document",
                "A resource position needs two integer coordinates.");
        position = new WorldPosition(x, y);
        return null;
    }

    private static Error? ReadSimulation(
        JsonElement raw, out RegionSimulationState simulation)
    {
        simulation = RegionSimulationState.Initial;
        if (raw.ValueKind == JsonValueKind.Undefined)
            return null;
        if (EnsureObject(raw, "last_completed_instant_ticks", "random_state")
            is { } error)
            return error;
        if (!ReadRequiredInt64(raw, "last_completed_instant_ticks", out var ticks)
            || !ReadRequiredInt64(raw, "random_state", out var randomState)
            || ticks < 0)
            return MakeError("content.invalid_document",
                "Initial simulation state is invalid.");
        simulation = new RegionSimulationState(
            new Core.Time.SimulationInstant(ticks), randomState);
        return null;
    }

    private static Error? EnsureObject(JsonElement raw, params string[] allowed)
    {
        if (raw.ValueKind != JsonValueKind.Object)
            return MakeError("content.invalid_document", "Expected a JSON object.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in raw.EnumerateObject())
        {
            if (!seen.Add(property.Name))
                return MakeError("content.parse_error",
                    $"Property '{property.Name}' appears twice.");
            if (!Array.Exists(allowed, name => name == property.Name))
                return MakeError("content.invalid_document",
                    $"Unknown world content field '{property.Name}'.");
        }
        return null;
    }

    private static Error? ReadArray(
        JsonElement raw, string name, bool required, out List<JsonElement> elements)
    {
        elements = [];
        if (raw.ValueKind == JsonValueKind.Undefined)
            return required
                ? MakeError("content.invalid_document", $"Missing array '{name}'.")
                : null;
        if (raw.ValueKind != JsonValueKind.Array)
            return MakeError("content.invalid_document", $"'{name}' must be an array.");
        elements = raw.EnumerateArray().ToList();
        return null;
    }

    private static Error? ReadRequiredId(
        JsonElement raw, string field, out ContentId id)
    {
        id = default;
        if (!raw.TryGetProperty(field, out var value)
            || value.ValueKind != JsonValueKind.String
            || !ContentId.TryParse(value.GetString(), out id))
            return MakeError("content.invalid_id", $"'{field}' is invalid.");
        return null;
    }

    private static Error? ReadOptionalId(
        JsonElement raw, string field, bool allowNull, out ContentId? id)
    {
        id = null;
        if (!raw.TryGetProperty(field, out var value)
            || value.ValueKind == JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.Null && allowNull)
            return null;
        if (value.ValueKind == JsonValueKind.String
            && ContentId.TryParse(value.GetString(), out var parsed))
        {
            id = parsed;
            return null;
        }
        return MakeError("content.invalid_id", $"'{field}' is invalid.");
    }

    private static Error? ReadRequiredString(
        JsonElement raw, string field, out string value)
    {
        value = string.Empty;
        if (!raw.TryGetProperty(field, out var element)
            || element.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(element.GetString()))
            return MakeError("content.invalid_document", $"'{field}' is required.");
        value = element.GetString()!;
        return null;
    }

    private static Error? ReadOptionalBool(
        JsonElement raw, string field, out bool value)
    {
        value = false;
        if (!raw.TryGetProperty(field, out var element)
            || element.ValueKind == JsonValueKind.Undefined)
            return null;
        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = element.GetBoolean();
            return null;
        }
        return MakeError("content.invalid_parameter", $"'{field}' must be boolean.");
    }

    private static Error? ReadTerrain(JsonElement raw, out TerrainKind terrain)
    {
        terrain = TerrainKind.Plain;
        if (!raw.TryGetProperty("terrain", out var element)
            || element.ValueKind == JsonValueKind.Undefined)
            return null;
        if (element.ValueKind == JsonValueKind.String
            && Enum.TryParse<TerrainKind>(element.GetString(), true, out terrain)
            && Enum.IsDefined(terrain))
            return null;
        return MakeError("content.invalid_parameter", "Unknown zone terrain.");
    }

    private static bool ReadRequiredInt64(
        JsonElement raw, string field, out long value)
    {
        value = 0;
        return raw.TryGetProperty(field, out var element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt64(out value);
    }

    private static bool ReadRequiredInt32(
        JsonElement raw, string field, out int value)
    {
        value = 0;
        return ReadRequiredInt64(raw, field, out var parsed)
            && parsed is >= int.MinValue and <= int.MaxValue
            && (value = (int)parsed) == parsed;
    }

    private static bool ReadRequiredDecimal(
        JsonElement raw, string field, out decimal value)
    {
        value = 0;
        return raw.TryGetProperty(field, out var element)
            && ReadDecimal(element, out value);
    }

    private static bool ReadDecimal(JsonElement element, out decimal value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number
            && element.TryGetDecimal(out value);
    }

    private static bool Contains(ZoneBounds outer, ZoneBounds inner)
        => inner.MinX >= outer.MinX && inner.MaxX <= outer.MaxX
            && inner.MinY >= outer.MinY && inner.MaxY <= outer.MaxY;

    private static Error Duplicate(ContentId id)
        => MakeError("content.duplicate_id", $"Duplicate world content id '{id}'.");

    private static Error Missing(ContentId source, ContentId target)
        => MakeError("content.missing_reference",
            $"'{source}' references missing world content '{target}'.");

    private static Error MakeError(string code, string message)
        => new(code, message, ErrorSeverity.Error);

    private static Result<WorldContentDefinitions?> Fail(Error error)
        => Result<WorldContentDefinitions?>.Failure(error);
}
