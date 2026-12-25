using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Content;
using Libert.Core.Identity;

// Internal CLI over the content editor: every mutating command runs the
// full catalog rule set before writing, so a refused command leaves the
// file untouched. Exit0 on success,1 on any refusal.
var arguments = args;
if (arguments.Length == 0)
    return Usage();

var command = arguments[0];
if (command is not ("validate" or "list" or "show" or "set-param"
    or "add-entry" or "remove-entry"))
    return Usage();

if (arguments.Length < 2)
    return Usage();
var path = arguments[1];

string json;
try
{
    json = File.ReadAllText(path);
}
catch (Exception exception) when (exception is IOException
    or UnauthorizedAccessException or FileNotFoundException)
{
    Console.Error.WriteLine($"lecture impossible : {exception.Message}");
    return 1;
}

var loaded = ContentEditor.Load(json);
if (loaded.IsFailure)
{
    Console.Error.WriteLine(
        $"{loaded.Error?.Code} - {loaded.Error?.Message}");
    return 1;
}

var editor = loaded.Value;
switch (command)
{
    case "validate":
    {
        var validation = editor.Validate();
        if (validation.IsFailure)
        {
            Console.Error.WriteLine(
                $"{validation.Error?.Code} - {validation.Error?.Message}");
            return 1;
        }

        Console.WriteLine("valide");
        return 0;
    }

    case "list":
    {
        var catalog = ContentCatalog.Load(editor.Serialize());
        if (catalog.IsFailure)
        {
            Console.Error.WriteLine(
                $"{catalog.Error?.Code} - {catalog.Error?.Message}");
            return 1;
        }

        foreach (var category in Enum.GetValues<ContentCategory>())
        {
            foreach (var entry in catalog.Value.OfCategory(category))
                Console.WriteLine($"{entry.Id}\t{entry.Category}");
        }
        return 0;
    }

    case "show":
    {
        if (arguments.Length < 3)
            return Usage();
        var catalog = ContentCatalog.Load(editor.Serialize());
        if (catalog.IsFailure)
        {
            Console.Error.WriteLine(
                $"{catalog.Error?.Code} - {catalog.Error?.Message}");
            return 1;
        }

        if (!ContentId.TryParse(arguments[2], out var shownId))
        {
            Console.Error.WriteLine(
                $"content.invalid_id - '{arguments[2]}' n'est pas un identifiant de contenu.");
            return 1;
        }

        var fetched = catalog.Value.Get(shownId);
        if (fetched.IsFailure)
        {
            Console.Error.WriteLine(
                $"{fetched.Error?.Code} - {fetched.Error?.Message}");
            return 1;
        }

        Console.WriteLine(JsonSerializer.Serialize(fetched.Value,
            new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    case "set-param":
    {
        if (arguments.Length < 5)
            return Usage();
        var set = editor.SetParameter(
            arguments[2], arguments[3], arguments[4]);
        if (set.IsFailure)
        {
            Console.Error.WriteLine(
                $"{set.Error?.Code} - {set.Error?.Message}");
            return 1;
        }

        return Save(editor, path);
    }

    case "add-entry":
    {
        if (arguments.Length < 4)
            return Usage();
        string? era = null;
        var eraIndex = Array.IndexOf(arguments, "--era");
        if (eraIndex >= 0 && eraIndex + 1 < arguments.Length)
            era = arguments[eraIndex + 1];
        if (!arguments.Contains("--force") && editor.Contains(arguments[2]))
        {
            Console.Error.WriteLine(
                $"content.entry_exists - '{arguments[2]}' existe deja ; "
                + "--force pour la remplacer (les parametres non repris sont perdus).");
            return 1;
        }

        var added = editor.UpsertEntry(arguments[2], arguments[3], era);
        if (added.IsFailure)
        {
            Console.Error.WriteLine(
                $"{added.Error?.Code} - {added.Error?.Message}");
            return 1;
        }

        return Save(editor, path);
    }

    case "remove-entry":
    {
        if (arguments.Length < 3)
            return Usage();
        var removed = editor.RemoveEntry(arguments[2]);
        if (removed.IsFailure)
        {
            Console.Error.WriteLine(
                $"{removed.Error?.Code} - {removed.Error?.Message}");
            return 1;
        }

        return Save(editor, path);
    }

    default:
        return Usage();
}

static int Save(ContentEditor editor, string path)
{
    var saved = editor.Save(path);
    if (saved.IsFailure)
    {
        Console.Error.WriteLine(
            $"{saved.Error?.Code} - {saved.Error?.Message}");
        return 1;
    }

    Console.WriteLine("écrit");
    return 0;
}

static int Usage()
{
    Console.Error.WriteLine(
        "usage : validate|list|show|set-param|add-entry|remove-entry"
        + " <fichier> [arguments]");
    Console.Error.WriteLine("  set-param <fichier> <id> <cle> <valeur>");
    Console.Error.WriteLine(
        "  add-entry <fichier> <id> <categorie> [--era <id>] [--force]");
    Console.Error.WriteLine("  remove-entry <fichier> <id>");
    return 1;
}
