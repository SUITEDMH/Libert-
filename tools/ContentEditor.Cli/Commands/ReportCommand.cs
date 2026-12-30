using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>Prints declaration provenance and localized labels without editing.</summary>
internal static class ReportCommand
{
    public static int Run(CommandLine commandLine)
    {
        var source = ContentPack.ReadAllText(commandLine.Path);
        if (source.IsFailure)
        {
            CommandLine.Report(source.Error);
            return 1;
        }

        var report = ContentPack.ProvenanceReport(source.Value);
        if (report.IsFailure)
        {
            CommandLine.Report(report.Error);
            return 1;
        }

        Console.Write(report.Value);
        return 0;
    }
}
