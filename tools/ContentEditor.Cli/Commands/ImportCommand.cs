using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>Imports a validated pack without modifying the target on any refusal.</summary>
internal static class ImportCommand
{
    public static int Run(CommandLine commandLine)
    {
        var targetPath = commandLine.Path;
        var sourcePath = commandLine.Positional(2);
        if (sourcePath is null)
            return CommandLine.ShowUsage();

        var replace = commandLine.Flag("--replace");
        if (replace && commandLine.Flag("--merge"))
        {
            CommandLine.Report(Error("content.invalid_document",
                "Choisissez --merge ou --replace, pas les deux."));
            return 1;
        }

        var target = ContentPack.ReadAllText(targetPath);
        if (target.IsFailure)
        {
            CommandLine.Report(target.Error);
            return 1;
        }
        var source = ContentPack.ReadAllText(sourcePath);
        if (source.IsFailure)
        {
            CommandLine.Report(source.Error);
            return 1;
        }

        var imported = ContentPack.Import(
            target.Value, source.Value,
            replace ? ContentImportMode.Replace : ContentImportMode.Merge);
        if (imported.IsFailure)
        {
            CommandLine.Report(imported.Error);
            return 1;
        }

        // The merged or replacement document has already passed the catalog
        // and semantic validators. WriteAtomic protects the target from a
        // partial write and from an accidental non-explicit overwrite.
        var written = ContentPack.WriteAtomic(targetPath, imported.Value, overwrite: true);
        if (written.IsFailure)
        {
            CommandLine.Report(written.Error);
            return 1;
        }

        Console.WriteLine($"Importé et validé : {targetPath}");
        Console.Write(ContentProvenanceReport.Build(
            ContentCatalog.Load(imported.Value).Value));
        return 0;
    }

    private static Libert.Core.Results.Error Error(string code, string message)
        => new(code, message, Libert.Core.Results.ErrorSeverity.Error);
}
