using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>
/// The document one command works on, opened once, plus the one save policy of
/// the CLI: a strict save first, and the repair write only when the document
/// was opened for repair and the refusal came from the catalog. A write that
/// failed on the file system is never bypassed.
/// </summary>
internal sealed class EditorSession
{
    private EditorSession(ContentEditor editor, string path)
    {
        Editor = editor;
        Path = path;
    }

    public ContentEditor Editor { get; }

    public string Path { get; }

    /// <summary>
    /// Reads and opens the file named by the invocation. Everything it refuses
    /// is already written on the standard error output: a caller only has to
    /// turn false into an exit code.
    /// </summary>
    public static bool TryOpen(CommandLine commandLine, out EditorSession session)
    {
        session = null!;

        string json;
        try
        {
            json = File.ReadAllText(commandLine.Path);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException or FileNotFoundException)
        {
            Console.Error.WriteLine($"lecture impossible : {exception.Message}");
            return false;
        }

        var loaded = commandLine.Repair
            ? ContentEditor.LoadForRepair(json)
            : ContentEditor.Load(json);
        if (loaded.IsFailure)
        {
            CommandLine.Report(loaded.Error);
            if (commandLine.Repair)
            {
                Console.Error.WriteLine(
                    "--repair ne peut rien sur ce document : le texte lui-meme"
                    + " doit etre corrige a la main.");
            }

            return false;
        }

        // A repair keeps refusing: say what the catalog says now, then let the
        // command work. The save decides what to write.
        foreach (var problem in loaded.Value.Problems)
        {
            var explanation = ContentVocabulary.Explain(problem);
            Console.Error.WriteLine($"encore refusé : {explanation.Sentence}");
            if (explanation.Detail is { } detail)
                Console.Error.WriteLine($"  {detail}");
        }

        session = new EditorSession(loaded.Value, commandLine.Path);
        return true;
    }

    public int Save()
    {
        var saved = Editor.Save(Path);
        if (saved.IsSuccess)
        {
            Console.WriteLine("Enregistré.");
            return 0;
        }

        if (!Editor.IsRepair || saved.Error?.Code == "content.save_failed")
        {
            CommandLine.Report(saved.Error);
            return 1;
        }

        var written = Editor.SaveRepair(Path);
        if (written.IsFailure)
        {
            CommandLine.Report(written.Error);
            return 1;
        }

        Console.WriteLine("Enregistré, mais le document reste refusé.");
        CommandLine.Report(saved.Error);
        return 1;
    }
}
