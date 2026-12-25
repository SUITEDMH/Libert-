using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Libert.Content;

/// <summary>
/// What a new entry needs before someone can fill it in: an identifier that does
/// not clash, and the few parameters that stop it from being an empty shell.
/// </summary>
/// <remarks>
/// The editor panel asks for a name, not an identifier: nobody outside the code
/// should have to know that ids are lower case and dot separated. This builds the
/// identifier from the name, using the prefix the document already uses, and the
/// panel shows the result so it is never a surprise.
/// </remarks>
public static class ContentEntryDefaults
{
    /// <summary>
    /// The identifier a new entry would get: document prefix, category, then the
    /// name as a slug. A name that is already taken gets _2, _3, and so on.
    /// Returns an empty string when the name has nothing usable in it.
    /// </summary>
    public static string SuggestId(string? name, string category,
        IEnumerable<string>? existingIds = null)
    {
        var slug = Slug(name);
        if (slug.Length == 0 || string.IsNullOrWhiteSpace(category))
            return string.Empty;

        var taken = new HashSet<string>(
            existingIds ?? [], StringComparer.Ordinal);
        var prefix = PrefixOf(taken);

        for (var attempt = 1; attempt <= 99; attempt++)
        {
            var segment = attempt == 1 ? slug : $"{slug}_{attempt}";
            var candidate = prefix.Length == 0
                ? $"{category}.{segment}"
                : $"{prefix}.{category}.{segment}";
            if (!taken.Contains(candidate))
                return candidate;
        }

        return string.Empty;
    }

    /// <summary>
    /// Parameters of a fresh entry, so it is usable the moment it is created: the
    /// name it shows, a grey colour for the things that are drawn, and the place
    /// it takes in the outfit list. Categories that need nothing else get their
    /// label only.
    /// </summary>
    public static JsonObject Parameters(string category, string? name, int order = 1)
    {
        var parameters = new JsonObject
        {
            ["label"] = new JsonObject { ["value"] = Paragraph(name) }
        };

        if (category is "item" or "appearance")
        {
            parameters["color_r"] = Colour();
            parameters["color_g"] = Colour();
            parameters["color_b"] = Colour();
        }

        if (category == "appearance")
        {
            parameters["order"] = new JsonObject
            {
                ["value"] = Math.Clamp(order, 1, 100),
                ["min"] = 1,
                ["max"] = 100
            };
        }

        return parameters;
    }

    /// <summary>
    /// Parameters of a copy: everything the original had, with a name that says
    /// it is a copy, so the two are told apart in every list. The bounds travel
    /// with the values, which is what keeps the copy legal.
    /// </summary>
    public static JsonObject CopiedParameters(JsonObject? source, string? copiedName)
    {
        var copy = source is null
            ? []
            : (JsonObject)source.DeepClone();

        copy["label"] = new JsonObject { ["value"] = Paragraph(copiedName) };
        return copy;
    }

    /// <summary>The document prefix, read from its identifiers: "prehistoire" here.</summary>
    public static string PrefixOf(IEnumerable<string> existingIds)
    {
        var first = existingIds.FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));
        if (first is null)
            return string.Empty;

        // Everything but the category and the name: an id is prefix.category.name.
        var segments = first.Split('.');
        return segments.Length <= 2
            ? string.Empty
            : string.Join('.', segments[..^2]);
    }

    /// <summary>
    /// "Épée en silex" becomes "epee_en_silex": accents dropped, lower case, one
    /// underscore between words, nothing else kept.
    /// </summary>
    public static string Slug(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var decomposed = name.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character)
                == UnicodeCategory.NonSpacingMark)
                continue;

            if (character is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(character);
                continue;
            }

            var lowered = char.ToLowerInvariant(character);
            if (lowered is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                builder.Append(lowered);
                continue;
            }

            if (lowered is ' ' or '-' or '_' or '\'' or '’' or '.')
                builder.Append('_');
        }

        var slug = builder.ToString();
        while (slug.Contains("__", StringComparison.Ordinal))
            slug = slug.Replace("__", "_", StringComparison.Ordinal);
        return slug.Trim('_');
    }

    private static JsonObject Colour() => new()
    {
        ["value"] = 0.5m,
        ["min"] = 0,
        ["max"] = 1
    };

    private static string Paragraph(string? name)
    {
        var text = (name ?? string.Empty).Trim();
        if (text.Length == 0)
            return "sans nom";
        return char.IsUpper(text[0]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;
    }
}
