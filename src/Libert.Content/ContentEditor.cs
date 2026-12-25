using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>
/// Internal editor of a versioned content document: edits happen on the
/// JSON tree, and every save re-runs the whole catalog rule set
/// (ids, categories, eras, references, cycles, parameters) through
/// <see cref="ContentCatalog.Load"/> before a single byte reaches the
/// file. A refused save leaves the file exactly as it was: the editor
/// can produce an invalid intermediate state in memory, never on disk
/// (docs/README § Règles documentaires).
/// The write itself is atomic: the document is written beside the target and
/// moved onto it, so an interrupted save leaves the previous version intact
/// instead of a truncated file the game cannot load. The bytes it produces do
/// not depend on the machine: line feeds only, and a final newline.
/// </summary>
public sealed class ContentEditor
{
    private static readonly JsonSerializerOptions EditorOptions = new()
    {
        WriteIndented = true
    };

    private readonly JsonNode _root;

    private ContentEditor(JsonNode root)
        => _root = root;

    /// <summary>Parses a document; a document the catalog would refuse
    /// cannot even open in the editor.</summary>
    public static Result<ContentEditor> Load(string json)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (Exception exception) when (exception is JsonException
            or ArgumentException or NotSupportedException)
        {
            // JsonNode refuses duplicate property names with an
            // ArgumentException, not a JsonException: a hostile document must
            // come back as a refusal, never as an exception escaping the editor.
            return Result<ContentEditor>.Failure(new Error(
                "content.invalid_document", exception.Message,
                ErrorSeverity.Error));
        }

        if (root is not JsonObject)
            return Result<ContentEditor>.Failure(new Error(
                "content.invalid_document",
                "The document must be a JSON object.", ErrorSeverity.Error));

        var validation = ContentCatalog.Load(json);
        if (validation.IsFailure)
            return Result<ContentEditor>.Failure(validation.Error!);

        return Result<ContentEditor>.Success(new ContentEditor(root));
    }

    /// <summary>The document as indented JSON, whatever its current
    /// state is; call <see cref="Validate"/> before trusting it.
    /// The bytes are the same on every machine: line feeds only, and a final
    /// newline, like the file the project keeps under version control. Without
    /// that, one save on Windows would turn the whole document into a diff of
    /// line endings and strip its last newline.</summary>
    public string Serialize()
        => _root.ToJsonString(EditorOptions).Replace("\r\n", "\n") + "\n";

    /// <summary>Runs every catalog rule over the current state.</summary>
    public Result Validate()
    {
        var validation = ContentCatalog.Load(Serialize());
        return validation.IsSuccess
            ? Result.Success()
            : Result.Failure(validation.Error!);
    }

    /// <summary>Validates, then writes the file. A refusal changes
    /// nothing on disk.</summary>
    public Result Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var validation = Validate();
        if (validation.IsFailure)
            return validation;

        // Written beside the document, then moved onto it: a crash, a full
        // disk or a game holding the file open leaves the previous version
        // intact instead of a truncated document the game cannot load. The
        // path itself is resolved inside the guard: an impossible path is a
        // refusal like any other, not an exception leaving the editor.
        string? temporary = null;
        try
        {
            var target = Path.GetFullPath(path);
            temporary = target + ".tmp";
            File.WriteAllText(temporary, Serialize());
            File.Move(temporary, target, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException or NotSupportedException
            or ArgumentException)
        {
            if (temporary is not null)
                Delete(temporary);
            return Failure("content.save_failed", exception.Message);
        }

        return Result.Success();
    }

    /// <summary>Adds an entry or replaces the one with the same id,
    /// keeping the document order for a replacement.</summary>
    public Result UpsertEntry(
        string id, string category, string? era = null,
        JsonObject? parameters = null, JsonArray? references = null)
    {
        if (!ContentId.TryParse(id, out var entryId))
            return Failure("content.invalid_id", $"'{id}' is not a content id.");

        var contents = Contents();
        var replacement = new JsonObject
        {
            ["id"] = entryId.Value.ToString(),
            ["category"] = category
        };
        if (era is not null)
            replacement["era"] = era;
        if (parameters is not null)
            replacement["parameters"] = parameters.DeepClone();
        if (references is not null)
            replacement["references"] = references.DeepClone();

        for (var index = 0; index < contents.Count; index++)
        {
            if (contents[index] is JsonObject existing
                && IdOf(existing) == entryId.Value)
            {
                contents[index] = replacement;
                return Result.Success();
            }
        }

        contents.Add(replacement);
        return Result.Success();
    }

    /// <summary>Removes the entry with the id. References left dangling
    /// are caught by the next validation, not hidden here.</summary>
    public Result RemoveEntry(string id)
    {
        if (!ContentId.TryParse(id, out var entryId))
            return Failure("content.invalid_id", $"'{id}' is not a content id.");

        var contents = Contents();
        for (var index = 0; index < contents.Count; index++)
        {
            if (contents[index] is JsonObject existing
                && IdOf(existing) == entryId.Value)
            {
                contents.RemoveAt(index);
                return Result.Success();
            }
        }

        return Failure("content.not_found",
            $"'{entryId}' is not in the document.");
    }

    /// <summary>Sets one parameter value on an entry: a value that reads as a
    /// JSON number becomes a number, everything else stays the text that was
    /// typed. The reading is invariant (no comma decimal, no group separator),
    /// so the same input gives the same document on every machine.</summary>
    public Result SetParameter(string id, string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            return Failure("content.invalid_parameter",
                "A parameter key cannot be empty.");

        var entry = Entry(id);
        if (entry.IsFailure)
            return Result.Failure(entry.Error!);

        if (entry.Value["parameters"] is not JsonObject parameters)
        {
            parameters = new JsonObject();
            entry.Value["parameters"] = parameters;
        }

        if (parameters[key] is not JsonObject parameter)
        {
            if (parameters.ContainsKey(key))
                return Failure("content.invalid_parameter",
                    $"'{key}' is not a parameter object.");
            parameter = new JsonObject();
            parameters[key] = parameter;
        }

        // Only the value moves: the bounds of the parameter stay put. A number
        // is read the way JSON writes it, in the invariant culture and without a
        // group separator, so "1,000" stays the text "1,000" instead of quietly
        // becoming 1000, and the result does not depend on the machine locale.
        parameter["value"] = TryParseNumber(value, out var number)
            ? JsonValue.Create(number)
            : JsonValue.Create(value);
        return Result.Success();
    }

    private Result<JsonObject> Entry(string id)
    {
        if (!ContentId.TryParse(id, out var entryId))
            return Result<JsonObject>.Failure(
                new Error("content.invalid_id", $"'{id}' is not a content id.",
                    ErrorSeverity.Error));

        var contents = Contents();
        foreach (var node in contents)
        {
            if (node is JsonObject existing
                && IdOf(existing) == entryId.Value)
                return Result<JsonObject>.Success(existing);
        }

        return Result<JsonObject>.Failure(
            new Error("content.not_found", $"'{entryId}' is not in the document.",
                ErrorSeverity.Error));
    }

    /// <summary>True when the document holds an entry with this id. A question,
    /// so it never adds the collection it is asked about.</summary>
    public bool Contains(string id)
        => ContentId.TryParse(id, out var entryId)
            && _root["contents"] is JsonArray contents
            && contents.Any(node => node is JsonObject entry
                && IdOf(entry) == entryId.Value);

    /// <summary>
    /// Id of an entry, or null when the node does not carry a string id. Reading
    /// it without throwing keeps a malformed document a refusal instead of an
    /// exception, even if the editor is handed a state the catalog never saw.
    /// </summary>
    private static string? IdOf(JsonObject entry)
        => entry["id"] is JsonValue value && value.TryGetValue<string>(out var id)
            ? id
            : null;

    /// <summary>
    /// Reads a number exactly as JSON writes one: invariant culture, exponent
    /// allowed, no group separator.
    /// </summary>
    private static bool TryParseNumber(string text, out decimal number)
        => decimal.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out number);

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException)
        {
            // Best effort: a leftover temporary file is harmless, the document
            // itself was never touched.
        }
    }

    private JsonArray Contents()
    {
        if (_root["contents"] is JsonArray contents)
            return contents;

        contents = [];
        _root["contents"] = contents;
        return contents;
    }

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));
}
