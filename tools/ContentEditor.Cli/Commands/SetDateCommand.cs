namespace Libert.Content.Cli;

/// <summary>Sets the date header, the one a repair may have to write: a
/// document copied by hand can arrive without one.</summary>
internal static class SetDateCommand
{
    public static int Run(EditorSession session, CommandLine commandLine)
    {
        var date = commandLine.Positional(2);
        if (date is null)
            return CommandLine.ShowUsage();

        var dated = session.Editor.SetDate(date);
        if (dated.IsFailure)
        {
            CommandLine.Report(dated.Error);
            return 1;
        }

        return session.Save();
    }
}
