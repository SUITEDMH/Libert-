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
/// </summary>
public sealed class ContentEditor
{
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
        catch (JsonException exception)
        {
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
    /// state is; call <see cref="Validate"/> before trusting it.</summary>
    public string Serialize()
        => _root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true
        });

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

        // Write aside, then swap: a crash mid-write can never leave a
        // half document where the rules once held.
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, Serialize());
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException)
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch (IOException)
            {
                // The refusal already says what matters; a leftover
                // temporary file is the lesser evil.
            }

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
                && existing["id"]?.GetValue<string>() == entryId.Value)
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
                && existing["id"]?.GetValue<string>() == entryId.Value)
            {
                contents.RemoveAt(index);
                return Result.Success();
            }
        }

        return Failure("content.not_found",
            $"'{entryId}' is not in the document.");
    }

    /// <summary>Sets one parameter value on an entry: numbers parse as
    /// numbers, everything else stays a string.</summary>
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

        // Only the value moves: the bounds of the parameter stay put.
        parameter["value"] = long.TryParse(value, out var whole)
            ? whole
            : decimal.TryParse(value, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture, out var number)
                ? number
                : value;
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
                && existing["id"]?.GetValue<string>() == entryId.Value)
                return Result<JsonObject>.Success(existing);
        }

        return Result<JsonObject>.Failure(
            new Error("content.not_found", $"'{entryId}' is not in the document.",
                ErrorSeverity.Error));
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
