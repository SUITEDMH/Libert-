using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>One line per entry, grouped by category in the order the document
/// groups them.</summary>
internal static class ListCommand
{
    public static int Run(EditorSession session)
    {
        var catalog = ContentCatalog.Load(session.Editor.Serialize());
        if (catalog.IsFailure)
        {
            CommandLine.Report(catalog.Error);
            return 1;
        }

        foreach (var category in Enum.GetValues<ContentCategory>())
        {
            foreach (var entry in catalog.Value.OfCategory(category))
                Console.WriteLine($"{entry.Id}\t{entry.Category}");
        }

        return 0;
    }
}
