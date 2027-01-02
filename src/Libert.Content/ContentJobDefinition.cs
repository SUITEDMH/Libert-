using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Content;

/// <summary>A job definition with validated production and career rules.</summary>
public sealed record ContentJobDefinition(
    ContentId Id,
    int Version,
    ContentId? Produces,
    ContentMetadata? Metadata,
    long XpGain = 1,
    long XpThreshold = 10,
    ContentId? RequiredSkill = null,
    int RequiredLevel = 0,
    ContentId? NextJob = null,
    bool AutoAssign = false,
    bool ProducesAny = false)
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
            if (key is not ("label" or "produces" or "produces_any" or "xp_gain" or "xp_threshold"
                or "required_skill" or "required_level" or "next_job" or "auto_assign"))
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

        // A single generic collector can gather several resources without
        // turning every gesture into a new profession. The flag is explicit:
        // legacy jobs keep their exact produces/resource matching rule.
        if (!TryInteger(entry, "produces_any", out var producesAnyValue, 0)
            || producesAnyValue is not (0 or 1))
            return Failure("content.out_of_range",
                $"produces_any de '{entry.Id}' doit valoir 0 ou 1.");
        var producesAny = producesAnyValue == 1;
        if (producesAny && produces is not null)
            return Failure("content.invalid_parameter",
                $"produces_any de '{entry.Id}' ne se combine pas avec produces.");

        if (!TryInteger(entry, "xp_gain", out var xpGain, 1) || xpGain < 0)
            return Failure("content.out_of_range", $"xp_gain de '{entry.Id}' doit être positif ou nul.");
        if (!TryInteger(entry, "xp_threshold", out var xpThreshold, 10) || xpThreshold <= 0)
            return Failure("content.out_of_range", $"xp_threshold de '{entry.Id}' doit être positif.");
        if (!TryInteger(entry, "required_level", out var requiredLevel, 0)
            || requiredLevel is < 0 or > 100)
            return Failure("content.out_of_range", $"required_level de '{entry.Id}' doit être entre 0 et 100.");

        ContentId? requiredSkill = null;
        if (entry.Parameters.TryGetValue("required_skill", out var skillParameter)
            && !skillParameter.IsNull)
        {
            if (skillParameter.Text is null
                || !ContentId.TryParse(skillParameter.Text, out var skillId))
                return Failure("content.invalid_parameter", $"required_skill de '{entry.Id}' est invalide.");
            var skill = catalog.Get(skillId);
            if (skill.IsFailure)
                return Failure("content.missing_reference", $"La compétence '{skillId}' est absente.");
            if (skill.Value.Category != ContentCategory.Skill)
                return Failure("content.incompatible_content", $"'{skillId}' n'est pas une compétence.");
            requiredSkill = skillId;
        }
        if (requiredSkill is null && requiredLevel != 0)
            return Failure("content.invalid_parameter",
                $"required_level de '{entry.Id}' exige required_skill.");

        ContentId? nextJob = null;
        if (entry.Parameters.TryGetValue("next_job", out var nextParameter)
            && !nextParameter.IsNull)
        {
            if (nextParameter.Text is null
                || !ContentId.TryParse(nextParameter.Text, out var nextId))
                return Failure("content.invalid_parameter", $"next_job de '{entry.Id}' est invalide.");
            var next = catalog.Get(nextId);
            if (next.IsFailure)
                return Failure("content.missing_reference", $"Le métier suivant '{nextId}' est absent.");
            if (next.Value.Category != ContentCategory.Job)
                return Failure("content.incompatible_content", $"'{nextId}' n'est pas un métier.");
            nextJob = nextId;
        }

        if (!TryInteger(entry, "auto_assign", out var autoAssignValue, 0)
            || autoAssignValue is not (0 or 1))
            return Failure("content.out_of_range", $"auto_assign de '{entry.Id}' doit valoir 0 ou 1.");
        var autoAssign = autoAssignValue == 1;
        if (autoAssign && nextJob is null)
            return Failure("content.missing_parameter",
                $"auto_assign=1 de '{entry.Id}' exige next_job.");

        return Result<ContentJobDefinition>.Success(new ContentJobDefinition(
            entry.Id, version, produces, entry.Metadata, xpGain, xpThreshold,
            requiredSkill, (int)requiredLevel, nextJob, autoAssign, producesAny));
    }

    private static bool TryInteger(
        ContentEntry entry, string name, out long value, long defaultValue)
    {
        value = defaultValue;
        if (!entry.Parameters.TryGetValue(name, out var parameter))
            return true;
        if (parameter.Number is not { } number || number != decimal.Truncate(number)
            || number < long.MinValue || number > long.MaxValue)
            return false;
        value = (long)number;
        return true;
    }

    private static Result<ContentJobDefinition> Failure(string code, string message)
        => Result<ContentJobDefinition>.Failure(
            new Error(code, message, ErrorSeverity.Error));
}
