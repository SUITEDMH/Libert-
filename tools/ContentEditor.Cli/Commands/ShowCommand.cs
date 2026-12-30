using Libert.Content;
using Libert.Core.Identity;

namespace Libert.Content.Cli;

/// <summary>
/// One entry, for a human: its name in French, the identifier to reuse in another
/// verb, then the parameters sorted by name with their bounds, their unit and one
/// line saying what they do.
/// </summary>
internal static class ShowCommand
{
    public static int Run(EditorSession session, CommandLine commandLine)
    {
        var rawId = commandLine.Positional(2);
        if (rawId is null)
            return CommandLine.ShowUsage();

        var catalog = ContentCatalog.Load(session.Editor.Serialize());
        if (catalog.IsFailure)
        {
            CommandLine.Report(catalog.Error);
            return 1;
        }

        if (!ContentId.TryParse(rawId, out var id))
        {
            CommandLine.Report(new Libert.Core.Results.Error(
                "content.invalid_id",
                $"'{rawId}' n'est pas un identifiant de contenu.",
                Libert.Core.Results.ErrorSeverity.Error));
            return 1;
        }

        var fetched = catalog.Value.Get(id);
        if (fetched.IsFailure)
        {
            CommandLine.Report(fetched.Error);
            return 1;
        }

        var entry = fetched.Value;
        var category = entry.Category.ToString().ToLowerInvariant();
        Console.WriteLine($"{ContentLocalization.Name(entry, ContentLocalization.CurrentLocale)}"
            + $"  ·  {ContentVocabulary.CategoryName(category)}");
        Console.WriteLine($"  identifiant : {entry.Id}");
        if (entry.Era is { } eraId)
            Console.WriteLine($"  époque : {eraId}");

        if (entry.Metadata is { } metadata)
        {
            Console.WriteLine($"  version de définition : {metadata.Version}"
                + $" · statut : {metadata.Status.ToString().ToLowerInvariant()}");
            Console.WriteLine($"  provenance : {metadata.Provenance.Kind}"
                + $" ({metadata.Provenance.Source})");
            if (metadata.Labels.Count > 0)
            {
                Console.WriteLine("  labels : " + string.Join(", ", metadata.Labels
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={pair.Value}")));
            }
        }
        else
        {
            Console.WriteLine("  métadonnées : non déclarées");
        }

        if (!entry.References.IsEmpty)
        {
            Console.WriteLine("  renvoie à : "
                + string.Join(", ", entry.References));
        }

        // Sorted by name: a document is read by a human, not by the order the
        // parameters happened to be built in.
        foreach (var pair in entry.Parameters
            .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            Console.WriteLine("  " + Line(pair.Key, pair.Value));
            if (ContentVocabulary.ParameterHelp(pair.Key) is { Length: > 0 } help)
                Console.WriteLine($"      {help}");
        }

        return 0;
    }

    /// <summary>"Nom = valeur (de a à b unité) [clef]", the shape the panel shows.</summary>
    private static string Line(string key, ContentParameter parameter)
    {
        var value = parameter.Number is { } number
            ? CommandLine.Number(number)
            : "\"" + parameter.Text + "\"";

        var line = $"{ContentVocabulary.ParameterName(key)} = {value}";
        if (parameter.Min is { } min && parameter.Max is { } max)
        {
            line += " (de " + CommandLine.Number(min)
                + " à " + CommandLine.Number(max);
            var unit = ContentVocabulary.ParameterUnit(key);
            line += string.IsNullOrEmpty(unit) ? ")" : $" {unit})";
        }
        else if (ContentVocabulary.ParameterUnit(key) is { Length: > 0 } unit)
        {
            line += $" ({unit})";
        }

        return line + $"  [{key}]";
    }
}
