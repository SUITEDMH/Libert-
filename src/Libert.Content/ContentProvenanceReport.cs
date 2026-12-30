using System.Globalization;

namespace Libert.Content;

/// <summary>Deterministic provenance and localization report for a catalog.</summary>
public static class ContentProvenanceReport
{
    /// <summary>
    /// One line per entry, in document order. Legacy entries are explicitly
    /// marked undeclared; the report never invents a source or claims that a
    /// human has validated the declared source.
    /// </summary>
    public static string Build(ContentCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var lines = new List<string>
        {
            $"document\tversion={catalog.Version.ToString(CultureInfo.InvariantCulture)}"
        };

        foreach (var entry in catalog.Entries)
        {
            var metadata = entry.Metadata;
            if (metadata is null)
            {
                lines.Add($"{entry.Id}\tlegacy\tmétadonnées non déclarées");
                continue;
            }

            var labels = metadata.Labels
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}={Clean(pair.Value)}");
            lines.Add(string.Join('\t',
                entry.Id.ToString(),
                $"version={metadata.Version.ToString(CultureInfo.InvariantCulture)}",
                $"statut={Status(metadata.Status)}",
                $"provenance={Kind(metadata.Provenance.Kind)}",
                $"source={Clean(metadata.Provenance.Source)}",
                "labels={" + string.Join(",", labels) + "}"));
        }

        return string.Join('\n', lines) + "\n";
    }

    private static string Status(ContentStatus status)
        => status switch
        {
            ContentStatus.Draft => "draft",
            ContentStatus.Proposed => "proposed",
            ContentStatus.Validated => "validated",
            ContentStatus.Obsolete => "obsolete",
            _ => "unknown"
        };

    private static string Kind(ContentProvenanceKind kind)
        => kind switch
        {
            ContentProvenanceKind.PrimarySource => "primary_source",
            ContentProvenanceKind.ScientificSynthesis => "scientific_synthesis",
            ContentProvenanceKind.Debate => "debate",
            ContentProvenanceKind.Fiction => "fiction",
            _ => "unknown"
        };

    private static string Clean(string? text)
        => (text ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
}
