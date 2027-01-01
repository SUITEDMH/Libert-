using System.Text.Json;

namespace Libert.Core.Entities;

/// <summary>
/// Strict JSON primitives shared by component codecs. A component payload is
/// part of a save: duplicate properties and unknown fields are refused instead
/// of being resolved implicitly by the reader.
/// </summary>
public static class ComponentCodecJson
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        // Duplicate detection is done by the property validators below. Parsing
        // with the default duplicate policy avoids a second, slower JSON pass.
        AllowDuplicateProperties = true,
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
            document = JsonDocument.Parse(json, ParseOptions);
            return true;
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentException or FormatException or InvalidOperationException
            or NotSupportedException or OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether every property in an object is in the allowed set, with no
    /// duplicate property. This is the validator for objects with optional
    /// fields; required fields are checked by the caller.
    /// </summary>
    public static bool HasOnlyProperties(
        JsonElement element, ReadOnlySpan<string> allowed)
        => HasProperties(element, allowed, requireAll: false);

    /// <summary>
    /// Whether an object contains exactly the allowed property set. Every
    /// allowed property is therefore present, and duplicate or unknown fields
    /// are refused without a second JSON parse.
    /// </summary>
    public static bool HasClosedProperties(
        JsonElement element, ReadOnlySpan<string> allowed)
        => HasProperties(element, allowed, requireAll: true);

    private static bool HasProperties(
        JsonElement element, ReadOnlySpan<string> allowed, bool requireAll)
    {
        if (element.ValueKind != JsonValueKind.Object || allowed.Length > 64)
            return false;

        // The codecs use small, fixed schemas. A bit mask keeps duplicate
        // detection allocation-free and bounded even for hostile input.
        var seen = 0UL;
        var count = 0;
        foreach (var property in element.EnumerateObject())
        {
            count++;
            if (count > allowed.Length)
                return false;

            var index = -1;
            for (var candidate = 0; candidate < allowed.Length; candidate++)
            {
                if (!string.Equals(property.Name, allowed[candidate],
                    StringComparison.Ordinal))
                    continue;
                index = candidate;
                break;
            }
            if (index < 0 || (seen & (1UL << index)) != 0)
                return false;
            seen |= 1UL << index;
        }

        if (!requireAll)
            return true;
        if (count != allowed.Length)
            return false;
        var expected = allowed.Length == 64
            ? ulong.MaxValue
            : (1UL << allowed.Length) - 1;
        return seen == expected;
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
