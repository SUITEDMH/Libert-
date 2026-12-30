using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>A job definition with its optional, validated production reference.</summary>
public sealed record ContentJobDefinition(
    ContentId Id,
    int Version,
    ContentId? Produces,
    ContentMetadata? Metadata)
{
    public static Result<ContentJobDefinition> FromEntry(
        ContentEntry entry,
        int documentVersion,
        ContentCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(catalog);
        if (entry.Category != ContentCategory.Job)
            return Failure("content.incompatible_content",
                $"'{entry.Id}' n'est pas un métier.");

        var version = entry.Metadata?.Version ?? documentVersion;
        if (version < 1)
            return Failure("content.invalid_document",
                "La version d'un métier doit être strictement positive.");

        foreach (var key in entry.Parameters.Keys)
        {
            if (key is not ("label" or "produces"))
                return Failure("content.unsupported_job",
                    $"Le paramètre '{key}' n'est pas pris en charge pour le métier '{entry.Id}'.");
        }

        ContentId? produces = null;
        if (entry.Parameters.TryGetValue("produces", out var parameter))
        {
            if (parameter.Text is null
                || !ContentId.TryParse(parameter.Text, out var producedId))
                return Failure("content.invalid_parameter",
                    $"Le métier '{entry.Id}' doit nommer un objet valide dans 'produces'.");

            var target = catalog.Get(producedId);
            if (target.IsFailure)
                return Failure("content.missing_reference",
                    $"Le métier '{entry.Id}' référence un objet absent : '{producedId}'.");
            if (target.Value.Category != ContentCategory.Item)
                return Failure("content.incompatible_content",
                    $"Le métier '{entry.Id}' ne peut produire qu'un objet, pas '{target.Value.Category}'.");
            produces = producedId;
        }

        return Result<ContentJobDefinition>.Success(
            new ContentJobDefinition(entry.Id, version, produces, entry.Metadata));
    }

    private static Result<ContentJobDefinition> Failure(string code, string message)
        => Result<ContentJobDefinition>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
