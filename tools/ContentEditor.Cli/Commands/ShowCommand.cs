using Libert.Content;
using Libert.Core.Identity;

namespace Libert.Content.Cli;

/// <summary>One entry, for a human: identity, era, references, then the
/// parameters sorted by name with their bounds.</summary>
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
            Console.Error.WriteLine(
                $"content.invalid_id - '{rawId}' n'est pas un identifiant de contenu.");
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
        var era = entry.Era is { } eraId ? eraId.ToString() : "(aucune)";
        var references = entry.References.IsEmpty
            ? "(aucune)"
            : string.Join(", ", entry.References);
        Console.WriteLine($"{entry.Id}  {category}");
        Console.WriteLine($"  ere : {era}");
        Console.WriteLine($"  references : {references}");

        // Sorted by name: a document is read by a human, not by the order the
        // parameters happened to be built in.
        foreach (var pair in entry.Parameters
            .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var parameter = pair.Value;
            var printed = parameter.Number is { } number
                ? CommandLine.Number(number)
                : "\"" + parameter.Text + "\"";
            if (parameter.Min is { } min && parameter.Max is { } max)
            {
                printed += " (" + CommandLine.Number(min)
                    + ".." + CommandLine.Number(max) + ")";
            }

            Console.WriteLine($"  {pair.Key} = {printed}");
        }

        return 0;
    }
}
