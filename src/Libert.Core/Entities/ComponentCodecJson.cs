using System.Text.Json;

namespace Libert.Core.Entities;

/// <summary>
/// Strict JSON primitives shared by component codecs. A component payload is
/// part of a save: duplicate properties and unknown fields are refused instead
/// of being resolved implicitly by the reader.
/// </summary>
public static class ComponentCodecJson
{
    private static readonly JsonDocumentOptions StrictOptions = new()
    {
        AllowDuplicateProperties = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 64,
        AllowTrailingCommas = false,
    };

    /// <summary>
    /// Parses a payload without throwing for malformed or missing input. The
    /// caller owns and must dispose a successful document.
    /// </summary>
    public static bool TryParse(string? json, out JsonDocument? document)
    {
        document = null;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            document = JsonDocument.Parse(json, StrictOptions);
            return true;
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentException or FormatException or InvalidOperationException
            or NotSupportedException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>Whether every property in an object is in the allowed set.</summary>
    public static bool HasOnlyProperties(
        JsonElement element, ReadOnlySpan<string> allowed)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return false;

        foreach (var property in element.EnumerateObject())
        {
            var known = false;
            for (var index = 0; index < allowed.Length; index++)
            {
                if (!string.Equals(property.Name, allowed[index],
                    StringComparison.Ordinal))
                    continue;
                known = true;
                break;
            }
            if (!known)
                return false;
        }
        return true;
    }

    public static bool TryGetInt32(
        JsonElement element, string name, out int value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var raw)
            && raw.ValueKind == JsonValueKind.Number
            && raw.TryGetInt32(out value);
    }

    public static bool TryGetInt64(
        JsonElement element, string name, out long value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var raw)
            && raw.ValueKind == JsonValueKind.Number
            && raw.TryGetInt64(out value);
    }

    public static bool TryGetByte(
        JsonElement element, string name, out byte value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var raw)
            && raw.ValueKind == JsonValueKind.Number
            && raw.TryGetByte(out value);
    }

    public static bool TryGetString(
        JsonElement element, string name, out string? value)
    {
        value = null;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var raw)
            && raw.ValueKind == JsonValueKind.String
            && (value = raw.GetString()) is not null;
    }

    public static bool TryGetGuid(
        JsonElement element, string name, out Guid value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out var raw)
            && raw.ValueKind == JsonValueKind.String
            && Guid.TryParse(raw.GetString(), out value)
            && value != Guid.Empty;
    }
}
