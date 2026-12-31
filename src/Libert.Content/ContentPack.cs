using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>How an imported pack is combined with the target document.</summary>
public enum ContentImportMode : byte
{
    /// <summary>Add new entries and refuse conflicting identifiers or world blocks.</summary>
    Merge,

    /// <summary>Replace the target with the validated source document.</summary>
    Replace
}

/// <summary>
/// Validated import and export of complete content documents. Both sides of an
/// import are validated before a merged document is produced; callers must write
/// the returned JSON with <see cref="WriteAtomic"/>, never patch a file in place.
/// </summary>
public static class ContentPack
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    /// <summary>Validates and canonicalizes a complete document for export.</summary>
    public static Result<string> Export(string json)
    {
        var opened = ContentEditor.Load(json);
        if (opened.IsFailure)
            return Result<string>.Failure(opened.Error!);

        var serialized = opened.Value.Serialize();
        var catalog = ContentCatalog.Load(serialized);
        if (catalog.IsFailure)
            return Result<string>.Failure(catalog.Error!);
        var semantic = ContentSemanticValidator.Validate(catalog.Value);
        return semantic.IsFailure
            ? Result<string>.Failure(semantic.Error!)
            : Result<string>.Success(serialized);
    }

    /// <summary>
    /// Validates the target and source, then returns either their replacement or
    /// a validated merge. A duplicate id with different content, or two different
    /// world blocks, is refused instead of silently choosing one side.
    /// </summary>
    public static Result<string> Import(
        string targetJson,
        string sourceJson,
        ContentImportMode mode = ContentImportMode.Merge)
    {
        if (mode == ContentImportMode.Replace)
        {
            var replacement = ContentEditor.Load(sourceJson);
            return replacement.IsFailure
                ? Result<string>.Failure(replacement.Error!)
                : Export(replacement.Value.Serialize());
        }
        if (mode != ContentImportMode.Merge)
            return Failure<string>("content.invalid_document",
                "Le mode d'import est inconnu.");

        var target = ContentEditor.Load(targetJson);
        if (target.IsFailure)
            return Result<string>.Failure(target.Error!);
        var source = ContentEditor.Load(sourceJson);
        if (source.IsFailure)
            return Result<string>.Failure(source.Error!);

        return Merge(target.Value, source.Value);
    }

    /// <summary>Reads a file and turns I/O failures into a coded refusal.</summary>
    public static Result<string> ReadAllText(string path)
    {
        try
        {
            return Result<string>.Success(File.ReadAllText(path));
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException or NotSupportedException
            or ArgumentException)
        {
            return Failure<string>("content.read_failed", exception.Message);
        }
    }

    /// <summary>
    /// Writes beside the destination and moves the completed file into place.
    /// An existing destination is protected unless <paramref name="overwrite"/>
    /// was explicitly requested.
    /// </summary>
    public static Result WriteAtomic(string path, string text, bool overwrite = false)
    {
        if (string.IsNullOrWhiteSpace(path))
            return Failure("content.save_failed", "Le chemin de destination est vide.");

        string? temporary = null;
        try
        {
            var target = Path.GetFullPath(path);
            if (File.Exists(target) && !overwrite)
                return Failure("content.destination_exists",
                    $"La destination existe déjà : '{target}'.");

            var directory = Path.GetDirectoryName(target);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return Failure("content.save_failed",
                    $"Le dossier de destination est absent : '{directory}'.");

            temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, text);
            File.Move(temporary, target, overwrite);
            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException or NotSupportedException
            or ArgumentException)
        {
            if (temporary is not null)
                Delete(temporary);
            return Failure("content.save_failed", exception.Message);
        }
    }

    /// <summary>Builds a deterministic, human-readable provenance report.</summary>
    public static Result<string> ProvenanceReport(string json)
    {
        var catalog = ContentCatalog.Load(json);
        if (catalog.IsFailure)
            return Result<string>.Failure(catalog.Error!);
        var semantic = ContentSemanticValidator.Validate(catalog.Value);
        return semantic.IsFailure
            ? Result<string>.Failure(semantic.Error!)
            : Result<string>.Success(ContentProvenanceReport.Build(catalog.Value));
    }

    private static Result<string> Merge(ContentEditor target, ContentEditor source)
    {
        var targetRoot = JsonNode.Parse(target.Serialize()) as JsonObject;
        var sourceRoot = JsonNode.Parse(source.Serialize()) as JsonObject;
        if (targetRoot is null || sourceRoot is null)
            return Failure<string>("content.invalid_document",
                "La racine d'un pack doit être un objet JSON.");

        var targetContents = targetRoot["contents"] as JsonArray;
        var sourceContents = sourceRoot["contents"] as JsonArray;
        if (targetContents is null || sourceContents is null)
            return Failure<string>("content.invalid_document",
                "Le champ contents doit être un tableau.");

        var merged = new JsonArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in targetContents)
        {
            var id = IdOf(node);
            if (id is null || !ids.Add(id))
                return Failure<string>("content.invalid_document",
                    "Une entrée cible est absente d'identifiant ou dupliquée.");
            merged.Add(node?.DeepClone());
        }

        foreach (var node in sourceContents)
        {
            var id = IdOf(node);
            if (id is null)
                return Failure<string>("content.invalid_document",
                    "Une entrée importée est absente d'identifiant.");

            if (ids.Contains(id))
            {
                var existing = merged.First(candidate => IdOf(candidate) == id);
                if (!JsonNode.DeepEquals(existing, node))
                    return Failure<string>("content.import_conflict",
                        $"L'entrée '{id}' existe avec un contenu différent.");
                continue; // Re-importing the same definition is idempotent.
            }

            merged.Add(node?.DeepClone());
            ids.Add(id);
        }

        targetRoot["contents"] = merged;
        if (sourceRoot["world"] is { } sourceWorld)
        {
            if (targetRoot["world"] is { } targetWorld)
            {
                if (!JsonNode.DeepEquals(targetWorld, sourceWorld))
                    return Failure<string>("content.import_conflict",
                        "Les deux packs déclarent des blocs world différents.");
            }
            else
            {
                targetRoot["world"] = sourceWorld.DeepClone();
            }
        }

        var serialized = targetRoot.ToJsonString(Pretty).Replace("\r\n", "\n") + "\n";
        return Export(serialized);
    }

    private static string? IdOf(JsonNode? node)
        => node is JsonObject entry
            && entry["id"] is JsonValue value
            && value.TryGetValue<string>(out var id)
                ? id
                : null;

    private static Result Failure(string code, string message)
        => Result.Failure(new Error(code, message, ErrorSeverity.Error));

    private static Result<T> Failure<T>(string code, string message)
        => Result<T>.Failure(new Error(code, message, ErrorSeverity.Error));

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException)
        {
            // The destination has already been protected; a leftover temporary
            // file is preferable to hiding the original write failure.
        }
    }
}
