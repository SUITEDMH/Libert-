using System.Text.Json;
using System.Text.Json.Serialization;

namespace Libert.Core.Identity;

/// <summary>
/// Identifies a versioned content definition independently from runtime entities.
/// </summary>
[JsonConverter(typeof(ContentIdJsonConverter))]
public readonly record struct ContentId
{
    public string Value { get; }

    private ContentId(string value) => Value = value;

    /// <summary>
    /// Parses a content key using the stable ASCII key format.
    /// </summary>
    public static bool TryParse(string? value, out ContentId contentId)
    {
        contentId = default;

        if (string.IsNullOrEmpty(value))
            return false;

        var segmentLength = 0;

        foreach (var character in value)
        {
            if (character == '.')
            {
                if (segmentLength == 0)
                    return false;

                segmentLength = 0;
                continue;
            }

            var isAllowed =
                character is >= 'a' and <= 'z' ||
                character is >= '0' and <= '9' ||
                character is '_' or '-';

            if (!isAllowed)
                return false;

            segmentLength++;
        }

        if (segmentLength == 0)
            return false;

        contentId = new ContentId(value);
        return true;
    }

    /// <summary>
    /// Creates a content key or throws when its format is invalid.
    /// </summary>
    public static ContentId Parse(string value)
        => TryParse(value, out var contentId)
            ? contentId
            : throw new ArgumentException(
                "Content ID must contain non-empty dot-separated ASCII segments using lowercase letters, digits, '_' or '-'.",
                nameof(value));

    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// Stores a content ID as text. Without it, reading JSON gives an empty ID and no error.
/// </summary>
public sealed class ContentIdJsonConverter : JsonConverter<ContentId>
{
    public override ContentId Read(
        ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String
            && ContentId.TryParse(reader.GetString(), out var contentId)
                ? contentId
                : throw new JsonException("A valid content ID is required.");

    public override void Write(
        Utf8JsonWriter writer, ContentId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.Value
            ?? throw new JsonException("An empty content ID cannot be written."));
}
