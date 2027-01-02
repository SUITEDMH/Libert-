using System.Collections.Immutable;
using Libert.Core.Activities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

public enum ContentActivityAction : byte
{
    Harvest,
    AssignJob,
    AddStock,
    Dig,
    Fell,
    Sort,
    Transport
}

/// <summary>
/// The executable subset of an activity content entry. Requirements are the
/// entry's validated content references; unsupported parameters are refused
/// instead of being silently ignored by a runtime.
/// </summary>
public sealed record ContentActivityDefinition(
    ActivityDefinition Definition,
    ContentActivityAction Action,
    ContentId? Resource,
    ContentId? Job,
    int Quantity,
    string Mode,
    ImmutableArray<ContentId> Requirements,
    ContentMetadata? Metadata)
{
    public const int MaxQuantity = 1000;

    public static Result<ContentActivityDefinition> FromEntry(
        ContentEntry entry,
        int documentVersion,
        ContentCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(catalog);
        if (entry.Category != ContentCategory.Activity)
            return Failure("content.incompatible_content",
                $"'{entry.Id}' n'est pas une activité.");

        var version = entry.Metadata?.Version ?? documentVersion;
        if (version < 1)
            return Failure("content.invalid_document",
                "La version d'une activité doit être strictement positive.");

        foreach (var key in entry.Parameters.Keys)
        {
            if (key is not ("label" or "action" or "resource" or "job" or "quantity" or "mode"))
                return Failure("content.unsupported_activity",
                    $"Le paramètre '{key}' n'est pas pris en charge pour l'activité '{entry.Id}'.");
        }

        if (!entry.Parameters.TryGetValue("action", out var actionParameter)
            || actionParameter.Text is not { } rawAction)
            return Failure("content.missing_parameter",
                $"L'activité '{entry.Id}' doit déclarer une action textuelle.");

        var action = rawAction.Trim().ToLowerInvariant() switch
        {
            "harvest" => ContentActivityAction.Harvest,
            "assign_job" => ContentActivityAction.AssignJob,
            "add_stock" => ContentActivityAction.AddStock,
            "dig" => ContentActivityAction.Dig,
            "fell" => ContentActivityAction.Fell,
            "sort" => ContentActivityAction.Sort,
            "transport" => ContentActivityAction.Transport,
            _ => (ContentActivityAction?)null
        };
        if (action is not { } parsedAction)
            return Failure("content.unsupported_activity",
                $"L'action '{rawAction}' n'est pas prise en charge pour '{entry.Id}'.");

        var mode = "manual";
        if (entry.Parameters.TryGetValue("mode", out var modeParameter))
        {
            if (modeParameter.Text is null
                || !string.Equals(modeParameter.Text.Trim(), "manual",
                    StringComparison.OrdinalIgnoreCase))
                return Failure("content.unsupported_activity",
                    $"Seul le mode 'manual' est pris en charge pour '{entry.Id}'.");
            mode = "manual";
        }

        var quantity = 1;
        var quantityDeclared = entry.Parameters.ContainsKey("quantity");
        if (quantityDeclared)
        {
            if (!entry.Parameters.TryGetValue("quantity", out var quantityParameter)
                || quantityParameter.Number is not { } rawQuantity
                || rawQuantity <= 0
                || rawQuantity > MaxQuantity
                || rawQuantity != decimal.Truncate(rawQuantity))
                return Failure("content.out_of_range",
                    $"La quantité de '{entry.Id}' doit être un entier entre 1 et {MaxQuantity}.");
            quantity = checked((int)rawQuantity);
        }

        ContentId? resource = null;
        if (entry.Parameters.TryGetValue("resource", out var resourceParameter))
        {
            if (resourceParameter.Text is null
                || !ContentId.TryParse(resourceParameter.Text, out var resourceId))
                return Failure("content.invalid_parameter",
                    $"La ressource de '{entry.Id}' doit être un identifiant de contenu valide.");
            var target = catalog.Get(resourceId);
            if (target.IsFailure)
                return Failure("content.missing_reference",
                    $"L'activité '{entry.Id}' référence une ressource absente : '{resourceId}'.");
            if (target.Value.Category != ContentCategory.Item)
                return Failure("content.incompatible_content",
                    $"La ressource de '{entry.Id}' doit être un objet.");
            resource = resourceId;
        }

        ContentId? job = null;
        if (entry.Parameters.TryGetValue("job", out var jobParameter))
        {
            if (jobParameter.Text is null
                || !ContentId.TryParse(jobParameter.Text, out var jobId))
                return Failure("content.invalid_parameter",
                    $"Le métier de '{entry.Id}' doit être un identifiant de contenu valide.");
            var target = catalog.Get(jobId);
            if (target.IsFailure)
                return Failure("content.missing_reference",
                    $"L'activité '{entry.Id}' référence un métier absent : '{jobId}'.");
            if (target.Value.Category != ContentCategory.Job)
                return Failure("content.incompatible_content",
                    $"La référence '{jobId}' n'est pas un métier.");
            var jobDefinition = ContentJobDefinition.FromEntry(
                target.Value, catalog.Version, catalog);
            if (jobDefinition.IsFailure)
                return Result<ContentActivityDefinition>.Failure(jobDefinition.Error!);
            job = jobId;
        }

        if (parsedAction == ContentActivityAction.AssignJob)
        {
            if (job is null)
                return Failure("content.missing_parameter",
                    $"L'activité '{entry.Id}' doit déclarer un métier avec 'job'.");
            if (resource is not null || quantityDeclared)
                return Failure("content.invalid_parameter",
                    $"Une activité assign_job n'accepte ni resource ni quantity.");
        }
        else if (parsedAction is ContentActivityAction.Sort or ContentActivityAction.Transport)
        {
            // Le tri porte sur tout le stock. Le transport porte sur l'entité
            // cible et son CarriedBy/Location : ni l'un ni l'autre n'a besoin
            // d'une ressource ou d'une quantité implicite.
            if (resource is not null || job is not null || quantityDeclared)
                return Failure("content.invalid_parameter",
                    $"Une activité {rawAction} n'accepte ni resource, ni job, ni quantity.");
        }
        else
        {
            if (resource is null)
                return Failure("content.missing_parameter",
                    $"L'activité '{entry.Id}' doit déclarer une ressource avec 'resource'.");
            if (job is not null)
                return Failure("content.invalid_parameter",
                    $"Une activité {rawAction} n'accepte pas de paramètre 'job'.");
        }

        var requirements = entry.References.ToBuilder();
        if (resource is { } requiredResource && !requirements.Contains(requiredResource))
            requirements.Add(requiredResource);
        if (job is { } requiredJob && !requirements.Contains(requiredJob))
            requirements.Add(requiredJob);

        return Result<ContentActivityDefinition>.Success(
            new ContentActivityDefinition(
                new ActivityDefinition(entry.Id, version), parsedAction,
                resource, job, quantity, mode, requirements.ToImmutable(), entry.Metadata));
    }

    private static Result<ContentActivityDefinition> Failure(string code, string message)
        => Result<ContentActivityDefinition>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
