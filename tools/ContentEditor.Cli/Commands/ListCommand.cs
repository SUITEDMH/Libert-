using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>
/// One line per entry, grouped by category in the order the document groups
/// them: the identifier first so it can be copied into another verb, then the
/// name a person reads, then the category in French.
/// </summary>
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
            var name = ContentVocabulary.CategoryName(
                category.ToString().ToLowerInvariant());
            foreach (var entry in catalog.Value.OfCategory(category))
                Console.WriteLine($"{entry.Id}\t{Readable(entry)}\t{name}");
        }

        return 0;
    }

    /// <summary>The label the document gives, or the last segment of the id.</summary>
    private static string Readable(ContentEntry entry)
        => ContentVocabulary.EntryName(
            entry.Id.ToString(),
            entry.Parameters.TryGetValue("label", out var label) ? label.Text : null);
}
