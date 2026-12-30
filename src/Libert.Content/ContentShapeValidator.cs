using System.Text.Json;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>
/// Rejects fields that the ordinary content DTOs would otherwise discard.
/// The world block is validated by <see cref="WorldContentLoader"/> and is
/// deliberately not traversed here.
/// </summary>
internal static class ContentShapeValidator
{
    private static readonly string[] DocumentFields = ["version", "date", "contents", "world"];
    private static readonly string[] EntryFields = ["id", "category", "era", "parameters", "references", "metadata"];
    private static readonly string[] ParameterFields = ["value", "min", "max"];
    private static readonly string[] MetadataFields = ["version", "status", "provenance", "labels"];
    private static readonly string[] ProvenanceFields = ["kind", "source"];

    public static Error? Validate(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null; // The DTO reader keeps its existing shape error.

        if (UnknownField(root, DocumentFields, "document") is { } documentError)
            return documentError;

        if (!TryGetProperty(root, "contents", out var contents)
            || contents.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var entry in contents.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
                continue;
            if (UnknownField(entry, EntryFields, "entry") is { } entryError)
                return entryError;

            if (TryGetProperty(entry, "parameters", out var parameters)
                && parameters.ValueKind == JsonValueKind.Object)
            {
                foreach (var parameter in parameters.EnumerateObject())
                {
                    if (parameter.Value.ValueKind == JsonValueKind.Object
                        && UnknownField(parameter.Value, ParameterFields,
                            $"parameter '{parameter.Name}'") is { } parameterError)
                        return parameterError;
                }
            }

            if (!TryGetProperty(entry, "metadata", out var metadata)
                || metadata.ValueKind != JsonValueKind.Object)
                continue;
            if (UnknownField(metadata, MetadataFields, "metadata") is { } metadataError)
                return metadataError;

            if (TryGetProperty(metadata, "provenance", out var provenance)
                && provenance.ValueKind == JsonValueKind.Object
                && UnknownField(provenance, ProvenanceFields, "provenance") is { } provenanceError)
                return provenanceError;
        }

        return null;
    }

    private static Error? UnknownField(
        JsonElement element,
        IReadOnlyCollection<string> allowed,
        string path)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (allowed.Any(name => string.Equals(
                    property.Name, name, StringComparison.OrdinalIgnoreCase)))
                continue;
            return new Error(
                "content.invalid_document",
                $"Champ '{property.Name}' inconnu sur {path}.",
                ErrorSeverity.Error);
        }
        return null;
    }

    private static bool TryGetProperty(
        JsonElement element,
        string name,
        out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}
