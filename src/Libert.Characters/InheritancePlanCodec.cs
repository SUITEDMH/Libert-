using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;
using Libert.Core.Time;

namespace Libert.Characters;

/// <summary>Serialization contract of <see cref="InheritancePlan"/>.</summary>
public sealed class InheritancePlanCodec : IComponentCodec<InheritancePlan>
{
    public ContentId Key { get; } = ContentId.Parse("character.inheritance_plan");

    public string Write(InheritancePlan component)
    {
        var validation = InheritancePlans.ValidateStructure(component);
        if (validation.IsFailure)
            throw new InvalidOperationException(
                $"The inheritance plan is invalid: {validation.Error?.Message}");

        var beneficiaries = new JsonArray();
        foreach (var beneficiary in component.Beneficiaries)
        {
            beneficiaries.Add(new JsonObject
            {
                ["recipient"] = beneficiary.Recipient.Value.ToString("D"),
                ["weight"] = beneficiary.Weight,
            });
        }

        return new JsonObject
        {
            ["mode"] = component.Mode.ToString(),
            ["beneficiaries"] = beneficiaries,
        }.ToJsonString();
    }

    public Result<InheritancePlan> Read(string json)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }

        if (node is not JsonObject obj
            || obj["mode"] is not JsonValue modeValue
            || !modeValue.TryGetValue<string>(out var modeText)
            || obj["beneficiaries"] is not JsonArray entries)
            return Invalid("The inheritance plan needs a mode and beneficiaries.");

        var mode = modeText switch
        {
            nameof(InheritanceDistributionMode.Equal) =>
                InheritanceDistributionMode.Equal,
            nameof(InheritanceDistributionMode.Weighted) =>
                InheritanceDistributionMode.Weighted,
            _ => (InheritanceDistributionMode?)null,
        };
        if (mode is not { } validMode || entries.Count == 0)
            return Invalid("The inheritance plan has an invalid mode or no beneficiaries.");

        var beneficiaries = new List<InheritanceBeneficiary>();
        var seen = new HashSet<Guid>();
        foreach (var entry in entries)
        {
            if (entry is not JsonObject item
                || item["recipient"] is not JsonValue recipientValue
                || !recipientValue.TryGetValue<string>(out var recipientText)
                || !Guid.TryParse(recipientText, out var recipientGuid)
                || recipientGuid == Guid.Empty
                || item["weight"] is not JsonValue weightValue
                || !weightValue.TryGetValue<long>(out var weight)
                || weight < 1
                || !seen.Add(recipientGuid))
                return Invalid("Every beneficiary needs a unique id and a positive weight.");

            beneficiaries.Add(new InheritanceBeneficiary(
                new EntityId(recipientGuid), weight));
        }

        var plan = new InheritancePlan(
            beneficiaries.ToImmutableArray(), validMode);
        var validation = InheritancePlans.ValidateStructure(plan);
        return validation.IsFailure
            ? Invalid(validation.Error?.Message ?? "Invalid inheritance plan.")
            : Result<InheritancePlan>.Success(plan);
    }

    private static Result<InheritancePlan> Invalid(string message)
        => Result<InheritancePlan>.Failure(new Error(
            "inheritance.plan_invalid", message, ErrorSeverity.Error));
}
