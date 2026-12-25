using System.Globalization;
using Libert.Content;
using Libert.Core.Identity;

// Internal CLI over the content editor: every mutating command runs the
// full catalog rule set before writing, so a refused command leaves the
// file untouched. Exit0 on success,1 on any refusal.
// --repair, last argument, opens a document the catalog refuses so it can be
// repaired: the repair is written even if the document is still refused, the
// remaining problem is printed, and the exit code says whether the document
// loads now. JSON that is not an object cannot be repaired here.
var arguments = args;
if (arguments.Length == 0)
    return Usage();

var repair = arguments.Contains("--repair");

var command = arguments[0];
if (command is not ("validate" or "list" or "show" or "set-param"
    or "add-entry" or "remove-entry" or "set-date"))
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

var loaded = repair ? ContentEditor.LoadForRepair(json) : ContentEditor.Load(json);
if (loaded.IsFailure)
{
    Console.Error.WriteLine(
        $"{loaded.Error?.Code} - {loaded.Error?.Message}");
    if (repair)
        Console.Error.WriteLine(
            "--repair ne peut rien sur ce document : le texte lui-meme doit etre corrige a la main.");
    return 1;
}

var editor = loaded.Value;
foreach (var problem in editor.Problems)
    Console.Error.WriteLine($"encore refuse : {problem.Code} - {problem.Message}");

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

        var entry = fetched.Value;
        var category = entry.Category.ToString().ToLowerInvariant();
        var era = entry.Era is { } eraId ? eraId.ToString() : "(aucune)";
        var references = entry.References.IsEmpty
            ? "(aucune)"
            : string.Join(", ", entry.References);
        Console.WriteLine($"{entry.Id}  {category}");
        Console.WriteLine($"  ere : {era}");
        Console.WriteLine($"  references : {references}");

        // Sorted by name: a document is read by a human, not by the order the
        // parameters happened to be built in.
        foreach (var pair in entry.Parameters
            .OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var parameter = pair.Value;
            var printed = parameter.Number is { } number
                ? number.ToString(CultureInfo.InvariantCulture)
                : "\"" + parameter.Text + "\"";
            if (parameter.Min is { } min && parameter.Max is { } max)
            {
                printed += " (" + min.ToString(CultureInfo.InvariantCulture)
                    + ".." + max.ToString(CultureInfo.InvariantCulture) + ")";
            }

            Console.WriteLine($"  {pair.Key} = {printed}");
        }

        return 0;
    }

    case "set-param":
    {
        if (arguments.Length < 5)
            return Usage();
        // Asked before the write: once the key exists, the document knows it,
        // and every typo would look like a known parameter.
        if (IsUnknownKey(editor, arguments[2], arguments[3]))
        {
            Console.Error.WriteLine(
                $"avertissement : '{arguments[3]}' n'est declare sur aucune "
                + "entree de cette categorie, la cle est ecrite quand meme");
        }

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
        var added = arguments.Contains("--force")
            ? editor.UpsertEntry(arguments[2], arguments[3], era)
            : editor.AddEntry(arguments[2], arguments[3], era);
        if (added.IsFailure)
        {
            Console.Error.WriteLine(
                $"{added.Error?.Code} - {added.Error?.Message}");
            if (added.Error?.Code == "content.entry_exists")
                Console.Error.WriteLine(
                    "--force pour la remplacer (les parametres non repris sont perdus).");
            return 1;
        }

        return Save(editor, path);
    }

    case "set-date":
    {
        if (arguments.Length < 3)
            return Usage();
        var dated = editor.SetDate(arguments[2]);
        if (dated.IsFailure)
        {
            Console.Error.WriteLine(
                $"{dated.Error?.Code} - {dated.Error?.Message}");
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

/// <summary>
/// True when no entry of that category declares the parameter yet. A document
/// the catalog refuses has nothing to compare with: no warning then.
/// </summary>
static bool IsUnknownKey(ContentEditor editor, string id, string key)
{
    if (!ContentId.TryParse(id, out var entryId))
        return false;

    var catalog = ContentCatalog.Load(editor.Serialize());
    if (catalog.IsFailure)
        return false;

    var found = catalog.Value.Get(entryId);
    if (found.IsFailure)
        return false;

    var category = found.Value.Category.ToString();
    return !editor.KnownParameterNames(category).Contains(key);
}

static int Save(ContentEditor editor, string path)
{
    var saved = editor.Save(path);
    if (saved.IsSuccess)
    {
        Console.WriteLine("écrit");
        return 0;
    }

    // A write that failed on the file system is not a validation refusal: no
    // repair mode makes it write.
    if (!editor.IsRepair || saved.Error?.Code == "content.save_failed")
    {
        Console.Error.WriteLine(
            $"{saved.Error?.Code} - {saved.Error?.Message}");
        return 1;
    }

    var written = editor.SaveRepair(path);
    if (written.IsFailure)
    {
        Console.Error.WriteLine(
            $"{written.Error?.Code} - {written.Error?.Message}");
        return 1;
    }

    Console.WriteLine("écrit, mais le document reste refuse");
    Console.Error.WriteLine(
        $"{saved.Error?.Code} - {saved.Error?.Message}");
    return 1;
}

static int Usage()
{
    Console.Error.WriteLine(
        "usage : validate|list|show|set-param|add-entry|remove-entry|set-date"
        + " <fichier> [arguments] [--repair]");
    Console.Error.WriteLine("  set-param <fichier> <id> <cle> <valeur>");
    Console.Error.WriteLine("  set-date <fichier> <date ISO 8601>");
    Console.Error.WriteLine(
        "  add-entry <fichier> <id> <categorie> [--era <id>] [--force]");
    Console.Error.WriteLine("  remove-entry <fichier> <id>");
    Console.Error.WriteLine(
        "  --repair : ouvre un document refuse par le catalogue pour le reparer,"
        + " et l'ecrit meme s'il reste refuse");
    return 1;
}
