using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>Adds an entry, refusing an id already taken unless the caller asks
/// for a replacement by name.</summary>
internal static class AddEntryCommand
{
    public static int Run(EditorSession session, CommandLine commandLine)
    {
        var id = commandLine.Positional(2);
        var category = commandLine.Positional(3);
        if (id is null || category is null)
            return CommandLine.ShowUsage();

        var era = commandLine.Option("--era");
        var added = commandLine.Flag("--force")
            ? session.Editor.UpsertEntry(id, category, era)
            : session.Editor.AddEntry(id, category, era);
        if (added.IsFailure)
        {
            CommandLine.Report(added.Error);
            if (added.Error?.Code == "content.entry_exists")
            {
                Console.Error.WriteLine(
                    "--force pour la remplacer (les parametres non repris"
                    + " sont perdus).");
            }

            return 1;
        }

        return session.Save();
    }
}
