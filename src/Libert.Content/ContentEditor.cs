using System.Collections.Immutable;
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
/// A document the catalog already refuses can be opened with
/// <see cref="LoadForRepair"/>: repairs are then saved with
/// <see cref="SaveRepair"/>, which does not pretend the document became valid.
/// </summary>
public sealed class ContentEditor
{
    private static readonly JsonSerializerOptions EditorOptions = new()
    {
        WriteIndented = true
    };

    private readonly JsonObject _root;
    private readonly ImmutableArray<Error> _problems;

    private ContentEditor(JsonObject root, ImmutableArray<Error> problems,
        bool isRepair)
    {
        _root = root;
        _problems = problems;
        IsRepair = isRepair;
    }

    /// <summary>What the catalog said about the document when it was opened.
    /// Empty for a document the game can load; the catalog stops at its first
    /// refusal, so a repair shows one problem at a time, the same one the game
    /// would report.</summary>
    public ImmutableArray<Error> Problems => _problems;

    /// <summary>True when the document was opened with
    /// <see cref="LoadForRepair"/>, the only way to reach
    /// <see cref="SaveRepair"/>.</summary>
    public bool IsRepair { get; }

    /// <summary>Opens a document; one the catalog refuses cannot open here,
    /// by contract: the editor only opens what the game can load. A refused
    /// document is opened with <see cref="LoadForRepair"/> instead.</summary>
    public static Result<ContentEditor> Load(string json)
    {
        var opened = Open(json);
        if (opened.IsFailure)
            return Result<ContentEditor>.Failure(opened.Error!);

        if (!opened.Value.Problems.IsEmpty)
            return Result<ContentEditor>.Failure(opened.Value.Problems[0]);

        return Result<ContentEditor>.Success(new ContentEditor(
            opened.Value.Root, ImmutableArray<Error>.Empty, isRepair: false));
    }

    /// <summary>Opens a document the catalog refuses, refusals and all, so it
    /// can be repaired. Only the text itself can stop this: JSON that is not an
    /// object, or not JSON at all, needs a hand and an editor before the tree
    /// can help.</summary>
    public static Result<ContentEditor> LoadForRepair(string json)
    {
        var opened = Open(json);
        if (opened.IsFailure)
            return Result<ContentEditor>.Failure(opened.Error!);

        return Result<ContentEditor>.Success(new ContentEditor(
            opened.Value.Root, opened.Value.Problems, isRepair: true));
    }

    private static Result<Opened> Open(string json)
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
            return Result<Opened>.Failure(new Error(
                "content.invalid_document", exception.Message,
                ErrorSeverity.Error));
        }

        if (root is not JsonObject document)
            return Result<Opened>.Failure(new Error(
                "content.invalid_document",
                "The document must be a JSON object.", ErrorSeverity.Error));

        var validation = ContentCatalog.Load(json);
        ImmutableArray<Error> problems;
        if (validation.IsSuccess)
        {
            problems = ImmutableArray<Error>.Empty;
        }
        else
        {
            problems = [validation.Error!];
        }

        return Result<Opened>.Success(new Opened(document, problems));
    }

    private sealed record Opened(JsonObject Root, ImmutableArray<Error> Problems);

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
        if (validation.IsFailure)
            return Result.Failure(validation.Error!);
        return ContentSemanticValidator.Validate(validation.Value);
    }

    /// <summary>Validates, then writes the file. A refusal changes
    /// nothing on disk.</summary>
    public Result Save(string path)
    {
        var validation = Validate();
        return validation.IsFailure ? validation : Write(path);
    }

    /// <summary>Writes the document even though the catalog still refuses it,
    /// for a document opened with <see cref="LoadForRepair"/>. The file was
    /// already refused before the repair started: the point is that a half
    /// finished repair reaches the disk instead of being lost, and that the
    /// caller, not this method, decides to go on. A document opened the normal
    /// way is refused here, so no game code can slip through this door.</summary>
    public Result SaveRepair(string path)
    {
        if (!IsRepair)
            return Failure("content.repair_required",
                "SaveRepair needs a document opened with LoadForRepair.");

        return Write(path);
    }

    private Result Write(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // Written beside the document, then moved onto it: a crash, a full
        // disk or a game holding the file open leaves the previous version
        // intact instead of a truncated document the game cannot load. The
        // path itself is resolved inside the guard: an impossible path is a
        // refusal like any other, not an exception leaving the editor.
        // This protects against a process dying, not against a power cut: no
        // write is flushed to the disk here, so the rename and the data can
        // still be lost together in the seconds that follow.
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

    /// <summary>
    /// Sets the date header, the one the catalog reads before anything else.
    /// It is the one header a repair can need and nothing else could write: a
    /// document copied by hand or merged from two files can arrive without one.
    /// The value is written as given, never guessed: an unreadable date is
    /// refused by the next validation, like any other refused field.
    /// </summary>
    public Result SetDate(string date)
    {
        if (string.IsNullOrWhiteSpace(date))
            return Failure("content.invalid_parameter",
                "A document date cannot be empty.");

        _root["date"] = date;
        return Result.Success();
    }

    /// <summary>Adds an entry, and refuses an id that is already taken: an
    /// existing entry is never overwritten by an addition. Replacing is
    /// <see cref="UpsertEntry"/>, which says so in its name.</summary>
    public Result AddEntry(
        string id, string category, string? era = null,
        JsonObject? parameters = null, JsonArray? references = null,
        JsonObject? metadata = null)
    {
        if (ContentId.TryParse(id, out var entryId) && Contains(entryId.Value))
            return Failure("content.entry_exists",
                $"'{entryId}' is already in the document.");

        return UpsertEntry(id, category, era, parameters, references, metadata);
    }

    /// <summary>Adds an entry or replaces the one with the same id, keeping the
    /// document order for a replacement. Parameters, references and other
    /// unpassed fields are replaced, but declared publication metadata is kept
    /// unless the caller supplies a new metadata object. Use SetMetadata to
    /// change or remove it explicitly.</summary>
    public Result UpsertEntry(
        string id, string category, string? era = null,
        JsonObject? parameters = null, JsonArray? references = null,
        JsonObject? metadata = null)
    {
        if (!ContentId.TryParse(id, out var entryId))
            return Failure("content.invalid_id", $"'{id}' is not a content id.");

        // The catalog reads the category without case, but a document that
        // says "Job" one day and "job" the next is a document whose diffs lie.
        // A known category is written the way the file already writes it; an
        // unknown one is written as typed, and the catalog refuses it.
        var canonical = Enum.GetNames<ContentCategory>()
            .FirstOrDefault(name => string.Equals(name, category,
                StringComparison.OrdinalIgnoreCase));

        var contents = Contents();
        var replacement = new JsonObject
        {
            ["id"] = entryId.Value,
            ["category"] = canonical is null
                ? category
                : canonical.ToLowerInvariant()
        };
        if (era is not null)
            replacement["era"] = era;
        if (parameters is not null)
            replacement["parameters"] = parameters.DeepClone();
        if (references is not null)
            replacement["references"] = references.DeepClone();
        if (metadata is not null)
            replacement["metadata"] = metadata.DeepClone();

        for (var index = 0; index < contents.Count; index++)
        {
            if (contents[index] is JsonObject existing
                && IdOf(existing) == entryId.Value)
            {
                // Replacing gameplay fields must not silently erase the
                // provenance and labels that make the definition traceable.
                if (metadata is null && existing["metadata"] is { } existingMetadata)
                    replacement["metadata"] = existingMetadata.DeepClone();
                contents[index] = replacement;
                return Result.Success();
            }
        }

        contents.Add(replacement);
        return Result.Success();
    }

    /// <summary>Sets or explicitly removes the metadata of an entry. The next
    /// validation decides whether the new object is acceptable, just like a
    /// parameter edit; an invalid save still leaves the file untouched.</summary>
    public Result SetMetadata(string id, JsonObject? metadata)
    {
        var entry = Entry(id);
        if (entry.IsFailure)
            return Result.Failure(entry.Error!);

        if (metadata is null)
            entry.Value.Remove("metadata");
        else
            entry.Value["metadata"] = metadata.DeepClone();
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
    /// The parameter names the document already declares on entries of this
    /// category, sorted. The editor has no schema and does not invent one: this
    /// is the only knowledge it can honestly offer, and it is enough to warn
    /// about a key that looks like a typo before it is written.
    /// </summary>
    public ImmutableArray<string> KnownParameterNames(string category)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        if (_root["contents"] is not JsonArray contents)
            return [];

        foreach (var node in contents)
        {
            if (node is not JsonObject entry
                || entry["category"] is not JsonValue categoryValue
                || !categoryValue.TryGetValue<string>(out var entryCategory)
                || !string.Equals(entryCategory, category,
                    StringComparison.OrdinalIgnoreCase)
                || entry["parameters"] is not JsonObject parameters)
                continue;

            foreach (var parameter in parameters)
                names.Add(parameter.Key);
        }

        return [.. names];
    }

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
