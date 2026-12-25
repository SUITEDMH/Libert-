using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>Runs every catalog rule over the document and says nothing else.</summary>
internal static class ValidateCommand
{
    public static int Run(EditorSession session)
    {
        var validation = session.Editor.Validate();
        if (validation.IsFailure)
        {
            CommandLine.Report(validation.Error);
            return 1;
        }

        Console.WriteLine("valide");
        return 0;
    }
}
