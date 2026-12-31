using System.Globalization;
using Libert.Content;

namespace Libert.Content.Cli;

/// <summary>
/// The arguments of one invocation, and the dispatch to the command they name.
/// Flags are free: they are read by the command that understands them, and the
/// positionals stay at the index the usage line shows, whatever order the flags
/// are given in.
/// </summary>
internal sealed record CommandLine(string Command, string Path, string[] Arguments)
{
    private static readonly string[] KnownCommands =
    [
        "validate", "list", "show", "set-param", "add-entry",
        "remove-entry", "set-date", "import", "export", "report"
    ];

    /// <summary>Command and path followed by the positional arguments, with
    /// options and their values removed. Indices therefore match the usage line.</summary>
    private string[] Positionals { get; init; } = [];
    private HashSet<string> RecognizedFlags { get; init; } = new(StringComparer.Ordinal);
    private Dictionary<string, string> Options { get; init; } = new(StringComparer.Ordinal);

    /// <summary>True when the document may be opened even though the catalog
    /// refuses it, so it can be repaired.</summary>
    public bool Repair => Flag("--repair");

    public static bool TryParse(string[] args, out CommandLine commandLine)
    {
        commandLine = null!;
        if (args.Length < 2 || !KnownCommands.Contains(args[0]))
            return false;

        var positionals = new List<string> { args[0] };
        var flags = new HashSet<string>(StringComparer.Ordinal);
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var optionsEnded = false;
        for (var index = 1; index < args.Length; index++)
        {
            var argument = args[index];
            if (!optionsEnded && argument == "--")
            {
                optionsEnded = true;
                continue;
            }
            if (!optionsEnded && IsPackCommand(args[0])
                && argument.StartsWith("--", StringComparison.Ordinal)
                && !IsKnownFlag(args[0], argument))
                return false;
            if (!optionsEnded && IsValueFlag(args[0], argument))
            {
                // A value option cannot silently degrade to an absent option:
                // that would change the meaning of the invocation.
                if (index + 1 >= args.Length
                    || args[index + 1] == "--"
                    || IsKnownFlag(args[0], args[index + 1]))
                    return false;
                flags.Add(argument);
                options[argument] = args[index + 1];
                index++;
                continue;
            }
            if (!optionsEnded && IsBooleanFlag(args[0], argument))
            {
                flags.Add(argument);
                continue;
            }
            positionals.Add(argument);
        }

        if (positionals.Count < 2)
            return false;
        if (IsPackCommand(args[0])
            && positionals.Count != (args[0] == "report" ? 2 : 3))
            return false;

        commandLine = new CommandLine(args[0], positionals[1], args)
        {
            Positionals = positionals.ToArray(),
            RecognizedFlags = flags,
            Options = options
        };
        return true;
    }

    /// <summary>Opens the document, then hands it to the command. The session
    /// prints why it could not open, so the caller only counts the failure.
    /// </summary>
    public int Run()
    {
        if (Command is "import" or "export" or "report")
        {
            if (Repair)
            {
                Report(new Libert.Core.Results.Error(
                    "content.repair_required",
                    "--repair n'est pas disponible pour import, export ou report.",
                    Libert.Core.Results.ErrorSeverity.Error));
                return 1;
            }

            return Command switch
            {
                "import" => ImportCommand.Run(this),
                "export" => ExportCommand.Run(this),
                "report" => ReportCommand.Run(this),
                _ => ShowUsage()
            };
        }

        if (!EditorSession.TryOpen(this, out var session))
            return 1;

        return Command switch
        {
            "validate" => ValidateCommand.Run(session),
            "list" => ListCommand.Run(session),
            "show" => ShowCommand.Run(session, this),
            "set-param" => SetParameterCommand.Run(session, this),
            "add-entry" => AddEntryCommand.Run(session, this),
            "set-date" => SetDateCommand.Run(session, this),
            "remove-entry" => RemoveEntryCommand.Run(session, this),
            _ => ShowUsage()
        };
    }

    /// <summary>The argument at that position, or null when it is missing.</summary>
    public string? Positional(int index)
        => index >= 0 && index < Positionals.Length ? Positionals[index] : null;

    public bool Flag(string name) => RecognizedFlags.Contains(name);

    /// <summary>The value declared for an option, or null when it is absent.</summary>
    public string? Option(string name)
        => Options.TryGetValue(name, out var value) ? value : null;

    private static bool IsPackCommand(string command)
        => command is "import" or "export" or "report";

    private static bool IsBooleanFlag(string command, string argument)
        => argument == "--repair"
            || command == "add-entry" && argument == "--force"
            || command == "import" && argument is "--merge" or "--replace"
            || command == "export" && argument == "--force";

    private static bool IsValueFlag(string command, string argument)
        => command == "add-entry" && argument == "--era";

    private static bool IsKnownFlag(string command, string argument)
        => IsBooleanFlag(command, argument) || IsValueFlag(command, argument);

    /// <summary>
    /// Prints a refusal the way the game shows it: a sentence anyone can read,
    /// then the code and the raw message underneath for whoever debugs.
    /// </summary>
    public static void Report(Libert.Core.Results.Error? error)
    {
        var explanation = ContentVocabulary.Explain(error);
        Console.Error.WriteLine(explanation.Sentence);
        if (explanation.Detail is { } detail)
            Console.Error.WriteLine($"  {detail}");
    }

    public static void Warn(string message)
        => Console.Error.WriteLine($"avertissement : {message}");

    /// <summary>One decimal format everywhere, whatever the machine's culture.</summary>
    public static string Number(decimal value)
        => value.ToString(CultureInfo.InvariantCulture);

    public static int ShowUsage()
    {
        Console.Error.WriteLine(
            "usage : " + string.Join("|", KnownCommands)
            + " <fichier> [arguments] [--repair]");
        Console.Error.WriteLine("  set-param <fichier> <id> <cle> <valeur>");
        Console.Error.WriteLine("  set-date <fichier> <date ISO 8601>");
        Console.Error.WriteLine(
            "  add-entry <fichier> <id> <categorie> [--era <id>] [--force]");
        Console.Error.WriteLine("  remove-entry <fichier> <id>");
        Console.Error.WriteLine("  import <cible> <pack> [--merge|--replace]");
        Console.Error.WriteLine("  export <source> <destination> [--force]");
        Console.Error.WriteLine("  report <fichier>");
        Console.Error.WriteLine(
            "  --repair : ouvre un document refuse par le catalogue pour le reparer,"
            + " et l'ecrit meme s'il reste refuse");
        return 1;
    }
}
