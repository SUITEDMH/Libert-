using Libert.Content;
using Libert.Core.Identity;

namespace Libert.Content.Cli;

/// <summary>Sets one parameter, and warns about a key the document does not
/// declare for that category before writing it.</summary>
internal static class SetParameterCommand
{
    public static int Run(EditorSession session, CommandLine commandLine)
    {
        var id = commandLine.Positional(2);
        var key = commandLine.Positional(3);
        var value = commandLine.Positional(4);
        if (id is null || key is null || value is null)
            return CommandLine.ShowUsage();

        // Asked before the write: once the key exists, the document knows it,
        // and every typo would look like a known parameter.
        if (IsUnknownKey(session.Editor, id, key))
        {
            CommandLine.Warn(
                $"« {key} » n'est utilisé par aucun élément de cette catégorie,"
                + " la valeur est écrite quand même");
        }

        var set = session.Editor.SetParameter(id, key, value);
        if (set.IsFailure)
        {
            CommandLine.Report(set.Error);
            return 1;
        }

        return session.Save();
    }

    /// <summary>True when no entry of that category declares the parameter yet.
    /// A document the catalog refuses has nothing to compare with: no warning
    /// then.</summary>
    private static bool IsUnknownKey(ContentEditor editor, string id, string key)
    {
        if (!ContentId.TryParse(id, out var entryId))
            return false;

        var catalog = ContentCatalog.Load(editor.Serialize());
        if (catalog.IsFailure)
            return false;

        var found = catalog.Value.Get(entryId);
        if (found.IsFailure)
            return false;

        var category = found.Value.Category.ToString();
        return !editor.KnownParameterNames(category).Contains(key);
    }
}
