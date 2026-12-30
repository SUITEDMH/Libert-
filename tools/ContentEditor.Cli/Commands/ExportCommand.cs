using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>Validates a source document and atomically exports its canonical JSON.</summary>
internal static class ExportCommand
{
    public static int Run(CommandLine commandLine)
    {
        var sourcePath = commandLine.Path;
        var destination = commandLine.Positional(2);
        if (destination is null)
            return CommandLine.ShowUsage();

        var source = ContentPack.ReadAllText(sourcePath);
        if (source.IsFailure)
        {
            CommandLine.Report(source.Error);
            return 1;
        }

        var exported = ContentPack.Export(source.Value);
        if (exported.IsFailure)
        {
            CommandLine.Report(exported.Error);
            return 1;
        }

        if (SamePath(sourcePath, destination))
        {
            CommandLine.Report(Error("content.destination_exists",
                "La source et la destination doivent être des fichiers différents."));
            return 1;
        }

        var written = ContentPack.WriteAtomic(
            destination, exported.Value, commandLine.Flag("--force"));
        if (written.IsFailure)
        {
            CommandLine.Report(written.Error);
            return 1;
        }

        Console.WriteLine($"Exporté et validé : {destination}");
        Console.Write(ContentProvenanceReport.Build(
            ContentCatalog.Load(exported.Value).Value));
        return 0;
    }

    private static bool SamePath(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
                StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is ArgumentException
            or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static Libert.Core.Results.Error Error(string code, string message)
        => new(code, message, Libert.Core.Results.ErrorSeverity.Error);
}
