using System.Globalization;

namespace Libert.Content;

/// <summary>Resolves declared labels without changing stable content identifiers.</summary>
public static class ContentLocalization
{
    /// <summary>
    /// Chooses an exact locale, then its neutral language, then French, then the
    /// legacy label parameter. If no locale was requested, French is tried first.
    /// The final fallback is the first declared label in ordinal order, or null
    /// when the entry declares no usable label at all.
    /// </summary>
    public static string? Label(ContentEntry entry, string? locale = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var metadata = entry.Metadata;
        if (metadata is not null)
        {
            if (!string.IsNullOrWhiteSpace(locale))
            {
                var requested = locale.Trim();
                if (metadata.Labels.TryGetValue(requested, out var exact)
                    && !string.IsNullOrWhiteSpace(exact))
                    return exact;

                var neutral = requested.Split('-')[0];
                if (metadata.Labels.TryGetValue(neutral, out var language)
                    && !string.IsNullOrWhiteSpace(language))
                    return language;

                var regional = metadata.Labels
                    .Where(pair => string.Equals(
                        pair.Key.Split('-')[0], neutral,
                        StringComparison.OrdinalIgnoreCase))
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => pair.Value)
                    .FirstOrDefault(label => !string.IsNullOrWhiteSpace(label));
                if (regional is not null)
                    return regional;
            }

            if (metadata.Labels.TryGetValue("fr", out var french)
                && !string.IsNullOrWhiteSpace(french))
                return french;

            if (entry.Parameters.TryGetValue("label", out var legacy)
                && !string.IsNullOrWhiteSpace(legacy.Text))
                return legacy.Text;

            var first = metadata.Labels
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => pair.Value)
                .FirstOrDefault(label => !string.IsNullOrWhiteSpace(label));
            if (first is not null)
                return first;
        }
        else if (entry.Parameters.TryGetValue("label", out var legacyParameter)
            && !string.IsNullOrWhiteSpace(legacyParameter.Text))
        {
            return legacyParameter.Text;
        }

        return null;
    }

    /// <summary>Localized display name with the existing vocabulary fallback.</summary>
    public static string Name(ContentEntry entry, string? locale = null)
        => ContentVocabulary.EntryName(entry.Id.ToString(), Label(entry, locale));

    /// <summary>Current UI locale, useful for CLI and Godot callers.</summary>
    public static string CurrentLocale => CultureInfo.CurrentUICulture.Name;
}
