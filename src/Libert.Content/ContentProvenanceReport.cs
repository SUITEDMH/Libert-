using System.Globalization;
using Libert.Core.Identity;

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
            var fields = new List<string> { entry.Id.ToString() };
            var metadata = entry.Metadata;
            if (metadata is null)
            {
                fields.Add("legacy");
                fields.Add("métadonnées non déclarées");
            }
            else
            {
                var labels = metadata.Labels
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={Clean(pair.Value)}");
                fields.Add($"version={metadata.Version.ToString(CultureInfo.InvariantCulture)}");
                fields.Add($"statut={Status(metadata.Status)}");
                fields.Add($"provenance={Kind(metadata.Provenance.Kind)}");
                fields.Add($"source={Clean(metadata.Provenance.Source)}");
                fields.Add("labels={" + string.Join(",", labels) + "}");
            }

            fields.AddRange(Traceability(entry, catalog));
            lines.Add(string.Join('\t', fields));
        }

        return string.Join('\n', lines) + "\n";
    }

    /// <summary>
    /// Adds the dependency and execution facts that make a job or activity
    /// traceable without changing its stable identifier. The report remains
    /// readable for a legacy or semantically invalid entry: raw declared
    /// parameters are shown when a semantic definition cannot be built.
    /// </summary>
    private static IEnumerable<string> Traceability(
        ContentEntry entry,
        ContentCatalog catalog)
    {
        var references = entry.References.ToList();
        ContentJobDefinition? job = null;
        ContentActivityDefinition? activity = null;

        if (entry.Category == ContentCategory.Job)
        {
            var parsed = ContentJobDefinition.FromEntry(entry, catalog.Version, catalog);
            if (parsed.IsSuccess)
            {
                job = parsed.Value;
                if (job.Produces is { } produced)
                    AddReference(references, produced);
            }
            else
            {
                AddParameterReference(entry, "produces", references);
            }
        }
        else if (entry.Category == ContentCategory.Activity)
        {
            var parsed = ContentActivityDefinition.FromEntry(entry, catalog.Version, catalog);
            if (parsed.IsSuccess)
            {
                activity = parsed.Value;
                foreach (var requirement in activity.Requirements)
                    AddReference(references, requirement);
            }
            else
            {
                AddParameterReference(entry, "resource", references);
                AddParameterReference(entry, "job", references);
            }
        }

        if (references.Count > 0 || entry.Category is ContentCategory.Job or ContentCategory.Activity)
        {
            var ordered = references
                .Distinct()
                .OrderBy(reference => reference.ToString(), StringComparer.Ordinal)
                .ToArray();
            yield return "references={"
                + string.Join(",", ordered.Select(reference => reference.ToString())) + "}";
        }

        if (job is not null)
        {
            if (job.Produces is { } produced)
                yield return $"produces={produced}";
            yield break;
        }

        if (activity is not null)
        {
            yield return $"action={ActionName(activity.Action)}";
            if (activity.Resource is { } resource)
                yield return $"resource={resource}";
            if (activity.Job is { } jobId)
                yield return $"job={jobId}";
            if (activity.Action is ContentActivityAction.Harvest
                or ContentActivityAction.AddStock
                or ContentActivityAction.Dig
                or ContentActivityAction.Fell)
                yield return "quantity=" + activity.Quantity.ToString(CultureInfo.InvariantCulture);
            yield return "mode=" + Clean(activity.Mode);
            yield break;
        }

        // A caller can build a report from a catalog that has not passed the
        // semantic validator. Keep the declared facts visible instead of
        // throwing or silently dropping the entry's traceability.
        if (entry.Category == ContentCategory.Job)
        {
            if (entry.Parameters.TryGetValue("produces", out var produces))
                yield return "produces=" + ParameterValue(produces);
        }
        else if (entry.Category == ContentCategory.Activity)
        {
            foreach (var name in new[] { "action", "resource", "job", "quantity", "mode" })
            {
                if (entry.Parameters.TryGetValue(name, out var parameter))
                    yield return name + "=" + ParameterValue(parameter);
            }
        }
    }

    private static void AddParameterReference(
        ContentEntry entry,
        string name,
        List<ContentId> references)
    {
        if (!entry.Parameters.TryGetValue(name, out var parameter)
            || parameter.Text is not { } text
            || !ContentId.TryParse(text, out var reference))
            return;
        AddReference(references, reference);
    }

    private static void AddReference(List<ContentId> references, ContentId reference)
    {
        if (!references.Contains(reference))
            references.Add(reference);
    }

    private static string ParameterValue(ContentParameter parameter)
        => parameter.Number is { } number
            ? number.ToString(CultureInfo.InvariantCulture)
            : Clean(parameter.Text);

    private static string ActionName(ContentActivityAction action)
        => action switch
        {
            ContentActivityAction.Harvest => "harvest",
            ContentActivityAction.AssignJob => "assign_job",
            ContentActivityAction.AddStock => "add_stock",
            ContentActivityAction.Dig => "dig",
            ContentActivityAction.Fell => "fell",
            ContentActivityAction.Sort => "sort",
            ContentActivityAction.Transport => "transport",
            _ => "unknown"
        };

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
