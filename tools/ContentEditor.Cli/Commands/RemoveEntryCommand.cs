namespace Libert.Content.Cli;

/// <summary>Removes an entry. A reference left dangling is caught by the save,
/// not hidden here.</summary>
internal static class RemoveEntryCommand
{
    public static int Run(EditorSession session, CommandLine commandLine)
    {
        var id = commandLine.Positional(2);
        if (id is null)
            return CommandLine.ShowUsage();

        var removed = session.Editor.RemoveEntry(id);
        if (removed.IsFailure)
        {
            CommandLine.Report(removed.Error);
            return 1;
        }

        return session.Save();
    }
}
