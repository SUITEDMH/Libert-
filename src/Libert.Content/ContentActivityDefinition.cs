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
    Transport,
    Extract,
    Hunt,
    Fish,
    Trap,
    Butcher,
    SortByState,
    Store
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

    // Extended J06 parameters stay optional on the record so the original
    // positional constructor remains source-compatible. FromEntry fills them
    // only for the actions whose contract declares them.
    public ContentId? Output { get; init; }
    public int OutputQuantity { get; init; } = 1;
    public ContentId? Remainder { get; init; }
    public int RemainderQuantity { get; init; } = 1;
    public ContentId? Tool { get; init; }
    public ContentId? Consumable { get; init; }
    public ContentId? Byproduct { get; init; }
    public int ByproductQuantity { get; init; } = 1;
    public decimal? SuccessChance { get; init; }
    public bool QuantityDeclared { get; init; }
    public ImmutableArray<ContentId> AcceptedResources { get; init; }
        = ImmutableArray<ContentId>.Empty;
    public string? Destination { get; init; }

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
            if (key is not ("label" or "action" or "resource" or "resource_any_of"
                or "destination" or "job" or "quantity" or "mode"
                or "output" or "output_quantity" or "remainder" or "remainder_quantity"
                or "tool" or "consumable" or "byproduct" or "byproduct_quantity"
                or "success_chance"))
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
            "extraire" => ContentActivityAction.Extract,
            "abattre_proie" => ContentActivityAction.Hunt,
            "pecher" => ContentActivityAction.Fish,
            "pieger" => ContentActivityAction.Trap,
            "depecer" => ContentActivityAction.Butcher,
            "trier_par_etat" => ContentActivityAction.SortByState,
            "ranger" => ContentActivityAction.Store,
            _ => (ContentActivityAction?)null
        };
        if (action is not { } parsedAction)
            return Failure("content.unsupported_activity",
                $"L'action '{rawAction}' n'est pas prise en charge pour '{entry.Id}'.");

        var mode = "manual";
        if (entry.Parameters.TryGetValue("mode", out var modeParameter))
        {
            if (modeParameter.Text is null)
                return Failure("content.invalid_parameter",
                    $"Le mode de '{entry.Id}' doit être textuel.");
            mode = modeParameter.Text.Trim().ToLowerInvariant();
            if (mode != "manual"
                && !(parsedAction == ContentActivityAction.Transport && mode == "deliver_stock"))
                return Failure("content.unsupported_activity",
                    $"Le mode '{mode}' n'est pas pris en charge pour '{entry.Id}'.");
        }

        var quantity = 1;
        var quantityDeclared = entry.Parameters.ContainsKey("quantity");
        if (quantityDeclared)
        {
            if (!TryPositiveInteger(entry, "quantity", out var rawQuantity)
                || rawQuantity is < 1 or > MaxQuantity)
                return Failure("content.out_of_range",
                    $"La quantité de '{entry.Id}' doit être un entier entre 1 et {MaxQuantity}.");
            quantity = rawQuantity;
        }

        var resourceResult = OptionalItem(entry, "resource", catalog);
        if (resourceResult.IsFailure)
            return Failure(resourceResult.Error!);
        var resource = resourceResult.Value;

        var acceptedResourcesResult = OptionalResourceSet(
            entry, "resource_any_of", catalog);
        if (acceptedResourcesResult.IsFailure)
            return Failure(acceptedResourcesResult.Error!);
        var acceptedResources = acceptedResourcesResult.Value;

        var destinationResult = OptionalDestination(entry, "destination");
        if (destinationResult.IsFailure)
            return Failure(destinationResult.Error!);
        var destination = destinationResult.Value;

        if (parsedAction != ContentActivityAction.Transport
            && (entry.Parameters.ContainsKey("resource_any_of")
                || entry.Parameters.ContainsKey("destination")))
            return Failure("content.invalid_parameter",
                $"resource_any_of et destination sont réservés au transport de '{entry.Id}'.");

        ContentId? job = null;
        if (entry.Parameters.TryGetValue("job", out var jobParameter))
        {
            if (jobParameter.Text is null
                || !ContentId.TryParse(jobParameter.Text, out var jobId))
                return Failure("content.invalid_parameter",
                    $"Le métier de '{entry.Id}' doit être un identifiant de contenu valide.");
            var target = catalog.Get(jobId);
            if (target.IsFailure || target.Value.Category != ContentCategory.Job)
                return Failure("content.incompatible_content",
                    $"La référence '{jobId}' n'est pas un métier.");
            var jobDefinition = ContentJobDefinition.FromEntry(
                target.Value, catalog.Version, catalog);
            if (jobDefinition.IsFailure)
                return Failure(jobDefinition.Error!);
            job = jobId;
        }

        var outputResult = OptionalItem(entry, "output", catalog);
        if (outputResult.IsFailure)
            return Failure(outputResult.Error!);
        var remainderResult = OptionalItem(entry, "remainder", catalog);
        if (remainderResult.IsFailure)
            return Failure(remainderResult.Error!);
        var toolResult = OptionalItem(entry, "tool", catalog);
        if (toolResult.IsFailure)
            return Failure(toolResult.Error!);
        var consumableResult = OptionalItem(entry, "consumable", catalog);
        if (consumableResult.IsFailure)
            return Failure(consumableResult.Error!);
        var byproductResult = OptionalItem(entry, "byproduct", catalog);
        if (byproductResult.IsFailure)
            return Failure(byproductResult.Error!);

        var outputQuantityResult = OptionalPositiveInteger(entry, "output_quantity");
        if (outputQuantityResult.IsFailure)
            return Failure(outputQuantityResult.Error!);
        var remainderQuantityResult = OptionalPositiveInteger(entry, "remainder_quantity");
        if (remainderQuantityResult.IsFailure)
            return Failure(remainderQuantityResult.Error!);
        var byproductQuantityResult = OptionalPositiveInteger(entry, "byproduct_quantity");
        if (byproductQuantityResult.IsFailure)
            return Failure(byproductQuantityResult.Error!);
        var chanceResult = OptionalChance(entry, "success_chance");
        if (chanceResult.IsFailure)
            return Failure(chanceResult.Error!);

        var output = outputResult.Value;
        var remainder = remainderResult.Value;
        var tool = toolResult.Value;
        var consumable = consumableResult.Value;
        var byproduct = byproductResult.Value;
        var outputQuantity = outputQuantityResult.Value ?? 1;
        var remainderQuantity = remainderQuantityResult.Value ?? 1;
        var byproductQuantity = byproductQuantityResult.Value ?? 1;
        var successChance = chanceResult.Value;

        var extendedKeys = new[]
        {
            "output", "output_quantity", "remainder", "remainder_quantity",
            "tool", "consumable", "byproduct", "byproduct_quantity", "success_chance"
        };
        var hasExtended = extendedKeys.Any(entry.Parameters.ContainsKey);
        var isLegacy = parsedAction is ContentActivityAction.Harvest
            or ContentActivityAction.AssignJob or ContentActivityAction.AddStock
            or ContentActivityAction.Dig or ContentActivityAction.Fell
            or ContentActivityAction.Sort;
        if (isLegacy && hasExtended)
            return Failure("content.invalid_parameter",
                $"L'activité '{entry.Id}' utilise des paramètres réservés aux nouveaux verbes J06.");

        switch (parsedAction)
        {
            case ContentActivityAction.AssignJob:
                if (job is null)
                    return Failure("content.missing_parameter",
                        $"L'activité '{entry.Id}' doit déclarer un métier avec 'job'.");
                if (resource is not null || quantityDeclared)
                    return Failure("content.invalid_parameter",
                        $"Une activité assign_job n'accepte ni resource ni quantity.");
                break;
            case ContentActivityAction.Sort:
                if (resource is not null || job is not null || quantityDeclared)
                    return Failure("content.invalid_parameter",
                        $"Une activité {rawAction} n'accepte ni resource, ni job, ni quantity.");
                break;
            case ContentActivityAction.Transport:
                if (resource is not null || job is not null || quantityDeclared || hasExtended)
                    return Failure("content.invalid_parameter",
                        $"Le transport n'accepte que resource_any_of, destination "
                        + "et le mode manual ou deliver_stock.");
                if (mode == "deliver_stock")
                {
                    if (destination is null)
                        return Failure("content.missing_parameter",
                            $"deliver_stock exige destination pour '{entry.Id}'.");
                    if (resource is not null || acceptedResources.Length > 0)
                        return Failure("content.invalid_parameter",
                            $"deliver_stock transfère tout le stock et n'accepte pas de filtre de ressource.");
                }
                break;
            case ContentActivityAction.Harvest:
            case ContentActivityAction.Dig:
            case ContentActivityAction.Fell:
            case ContentActivityAction.AddStock:
                if (resource is null)
                    return Failure("content.missing_parameter",
                        $"L'activité '{entry.Id}' doit déclarer une ressource avec 'resource'.");
                if (job is not null)
                    return Failure("content.invalid_parameter",
                        $"Une activité {rawAction} n'accepte pas de paramètre 'job'.");
                break;
            case ContentActivityAction.Extract:
                if (resource is null || job is not null || !quantityDeclared || quantity != 1)
                    return Failure("content.invalid_parameter",
                        $"extraire exige resource, quantity=1 et aucun métier.");
                if (output is null || outputQuantityResult.Value is null
                    || remainder is null || remainderQuantityResult.Value is null)
                    return Failure("content.missing_parameter",
                        $"extraire exige output, output_quantity, remainder et remainder_quantity.");
                if (tool is not null || consumable is not null || successChance is not null)
                    return Failure("content.invalid_parameter",
                        $"extraire n'accepte pas les paramètres de risque.");
                if (byproduct is null && byproductQuantityResult.Value is not null)
                    return Failure("content.invalid_parameter",
                        $"byproduct_quantity exige byproduct pour extraire.");
                break;
            case ContentActivityAction.Hunt:
                if (resource is null || job is not null || !quantityDeclared || quantity != 1)
                    return Failure("content.invalid_parameter",
                        $"abattre_proie exige resource, quantity=1 et aucun métier.");
                if (remainder is null || remainderQuantityResult.Value is null
                    || successChance is null)
                    return Failure("content.missing_parameter",
                        $"abattre_proie exige remainder, remainder_quantity et success_chance.");
                if (output is not null || outputQuantityResult.Value is not null
                    || byproduct is not null || byproductQuantityResult.Value is not null)
                    return Failure("content.invalid_parameter",
                        $"abattre_proie ne produit pas de stock direct ; utilisez remainder.");
                break;
            case ContentActivityAction.Fish:
                if (resource is null || job is not null || tool is null || successChance is null)
                    return Failure("content.missing_parameter",
                        $"pecher exige resource, tool et success_chance.");
                if (output is not null || outputQuantityResult.Value is not null
                    || remainder is not null || remainderQuantityResult.Value is not null
                    || byproduct is not null || byproductQuantityResult.Value is not null)
                    return Failure("content.invalid_parameter",
                        $"pecher transfère resource au stock et n'accepte pas output ou remainder.");
                break;
            case ContentActivityAction.Trap:
                if (resource is null || job is not null || tool is null || successChance is null)
                    return Failure("content.missing_parameter",
                        $"pieger exige resource, tool et success_chance.");
                if (output is not null || outputQuantityResult.Value is not null
                    || byproduct is not null || byproductQuantityResult.Value is not null)
                    return Failure("content.invalid_parameter",
                        $"pieger n'accepte pas output ou byproduct.");
                if (remainder is not null)
                {
                    if (remainderQuantityResult.Value is null || quantity != 1)
                        return Failure("content.invalid_parameter",
                            $"pieger avec remainder exige quantity=1 et remainder_quantity.");
                }
                else if (remainderQuantityResult.Value is not null)
                {
                    return Failure("content.invalid_parameter",
                        $"remainder_quantity exige remainder pour pieger.");
                }
                break;
            case ContentActivityAction.Butcher:
                if (resource is null || job is not null || !quantityDeclared || quantity != 1)
                    return Failure("content.invalid_parameter",
                        $"depecer exige resource, quantity=1 et aucun métier.");
                if (output is null || outputQuantityResult.Value is null)
                    return Failure("content.missing_parameter",
                        $"depecer exige output et output_quantity.");
                if (byproduct is not null && byproductQuantityResult.Value is null)
                    return Failure("content.missing_parameter",
                        $"byproduct_quantity est requis avec byproduct.");
                if (byproduct is null && byproductQuantityResult.Value is not null)
                    return Failure("content.invalid_parameter",
                        $"byproduct_quantity exige byproduct.");
                if (remainder is not null || remainderQuantityResult.Value is not null
                    || tool is not null || consumable is not null || successChance is not null)
                    return Failure("content.invalid_parameter",
                        $"depecer n'accepte pas remainder, outil, consommable ou risque.");
                break;
            case ContentActivityAction.SortByState:
                if (resource is not null || job is not null || quantityDeclared || hasExtended)
                    return Failure("content.invalid_parameter",
                        $"trier_par_etat ne prend aucun paramètre de ressource, quantité ou risque.");
                break;
            case ContentActivityAction.Store:
                // Ranger can either transfer a whole target (no parameters) or
                // an explicitly declared resource/quantity pair. A half pair is
                // ambiguous and is refused instead of being guessed.
                if ((resource is null && quantityDeclared)
                    || (resource is not null && !quantityDeclared))
                    return Failure("content.invalid_parameter",
                        $"ranger exige resource et quantity ensemble, ou aucun des deux.");
                if (job is not null || hasExtended)
                    return Failure("content.invalid_parameter",
                        $"ranger n'accepte que resource et quantity.");
                break;
            default:
                return Failure("content.unsupported_activity",
                    $"L'action de '{entry.Id}' n'est pas prise en charge.");
        }

        var requirements = entry.References.ToBuilder();
        foreach (var required in new[] { resource, job, output, remainder, tool, consumable, byproduct })
        {
            if (required is { } requiredId && !requirements.Contains(requiredId))
                requirements.Add(requiredId);
        }
        foreach (var required in acceptedResources)
        {
            if (!requirements.Contains(required))
                requirements.Add(required);
        }

        return Result<ContentActivityDefinition>.Success(
            new ContentActivityDefinition(
                new ActivityDefinition(entry.Id, version), parsedAction,
                resource, job, quantity, mode, requirements.ToImmutable(), entry.Metadata)
            {
                Output = output,
                OutputQuantity = outputQuantity,
                Remainder = remainder,
                RemainderQuantity = remainderQuantity,
                Tool = tool,
                Consumable = consumable,
                Byproduct = byproduct,
                ByproductQuantity = byproductQuantity,
                SuccessChance = successChance,
                QuantityDeclared = quantityDeclared,
                AcceptedResources = acceptedResources,
                Destination = destination
            });
    }

    private static Result<ImmutableArray<ContentId>> OptionalResourceSet(
        ContentEntry entry, string name, ContentCatalog catalog)
    {
        if (!entry.Parameters.TryGetValue(name, out var parameter))
            return Result<ImmutableArray<ContentId>>.Success(ImmutableArray<ContentId>.Empty);
        if (parameter.Text is not { } text)
            return Result<ImmutableArray<ContentId>>.Failure(ParameterError(
                $"Le paramètre '{name}' de '{entry.Id}' doit être une liste d'identifiants d'objets."));

        var builder = ImmutableArray.CreateBuilder<ContentId>();
        var seen = new HashSet<ContentId>();
        foreach (var raw in text.Split('|', StringSplitOptions.TrimEntries))
        {
            if (string.IsNullOrWhiteSpace(raw)
                || !ContentId.TryParse(raw, out var id))
                return Result<ImmutableArray<ContentId>>.Failure(ParameterError(
                    $"Le paramètre '{name}' de '{entry.Id}' contient un identifiant invalide."));
            var target = catalog.Get(id);
            if (target.IsFailure || target.Value.Category != ContentCategory.Item)
                return Result<ImmutableArray<ContentId>>.Failure(ParameterError(
                    $"Le paramètre '{name}' de '{entry.Id}' référence '{id}' qui n'est pas un objet."));
            if (!seen.Add(id))
                return Result<ImmutableArray<ContentId>>.Failure(ParameterError(
                    $"Le paramètre '{name}' de '{entry.Id}' répète '{id}'."));
            builder.Add(id);
        }
        if (builder.Count == 0)
            return Result<ImmutableArray<ContentId>>.Failure(ParameterError(
                $"Le paramètre '{name}' de '{entry.Id}' doit nommer au moins un objet."));
        return Result<ImmutableArray<ContentId>>.Success(builder.ToImmutable());
    }

    private static Result<string?> OptionalDestination(ContentEntry entry, string name)
    {
        if (!entry.Parameters.TryGetValue(name, out var parameter))
            return Result<string?>.Success(null);
        if (parameter.Text is not { } text || string.IsNullOrWhiteSpace(text))
            return Result<string?>.Failure(ParameterError(
                $"Le paramètre '{name}' de '{entry.Id}' doit nommer une zone de destination."));
        return Result<string?>.Success(text.Trim());
    }

    private static Error ParameterError(string message)
        => new("content.invalid_parameter", message, ErrorSeverity.Error);

    private static Result<ContentId?> OptionalItem(
        ContentEntry entry, string name, ContentCatalog catalog)
    {
        if (!entry.Parameters.TryGetValue(name, out var parameter))
            return Result<ContentId?>.Success(null);
        if (parameter.Text is null || !ContentId.TryParse(parameter.Text, out var id))
            return Result<ContentId?>.Failure(new Error("content.invalid_parameter",
                $"Le paramètre '{name}' de '{entry.Id}' doit être un identifiant d'objet.",
                ErrorSeverity.Error));
        var target = catalog.Get(id);
        if (target.IsFailure)
            return Result<ContentId?>.Failure(new Error("content.missing_reference",
                $"L'activité '{entry.Id}' référence '{id}' absente pour '{name}'.",
                ErrorSeverity.Error));
        if (target.Value.Category != ContentCategory.Item)
            return Result<ContentId?>.Failure(new Error("content.incompatible_content",
                $"Le paramètre '{name}' de '{entry.Id}' doit nommer un objet.",
                ErrorSeverity.Error));
        return Result<ContentId?>.Success(id);
    }

    private static Result<int?> OptionalPositiveInteger(ContentEntry entry, string name)
    {
        if (!entry.Parameters.ContainsKey(name))
            return Result<int?>.Success(null);
        if (!TryPositiveInteger(entry, name, out var value) || value > MaxQuantity)
            return Result<int?>.Failure(new Error("content.out_of_range",
                $"Le paramètre '{name}' de '{entry.Id}' doit être un entier entre 1 et {MaxQuantity}.",
                ErrorSeverity.Error));
        return Result<int?>.Success(value);
    }

    private static bool TryPositiveInteger(ContentEntry entry, string name, out int value)
    {
        value = 0;
        if (!entry.Parameters.TryGetValue(name, out var parameter)
            || parameter.Number is not { } number
            || number <= 0 || number > MaxQuantity || number != decimal.Truncate(number))
            return false;
        value = (int)number;
        return true;
    }

    private static Result<decimal?> OptionalChance(ContentEntry entry, string name)
    {
        if (!entry.Parameters.TryGetValue(name, out var parameter))
            return Result<decimal?>.Success(null);
        if (parameter.Number is not { } chance || chance < 0 || chance > 1)
            return Result<decimal?>.Failure(new Error("content.out_of_range",
                $"Le paramètre '{name}' de '{entry.Id}' doit être compris entre 0 et 1.",
                ErrorSeverity.Error));
        return Result<decimal?>.Success(chance);
    }

    private static Result<ContentActivityDefinition> Failure(string code, string message)
        => Result<ContentActivityDefinition>.Failure(
            new Error(code, message, ErrorSeverity.Error));

    private static Result<ContentActivityDefinition> Failure(Error error)
        => Result<ContentActivityDefinition>.Failure(error);
}
