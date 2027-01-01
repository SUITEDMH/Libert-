using System.Collections.Immutable;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>Serialization contract of <see cref="InheritancePlan"/>.</summary>
public sealed class InheritancePlanCodec : IComponentCodec<InheritancePlan>
{
    public ContentId Key { get; } = ContentId.Parse("character.inheritance_plan");

    public string Write(InheritancePlan component)
    {
        ArgumentNullException.ThrowIfNull(component);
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
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The inheritance plan is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["mode", "beneficiaries"])
                || !ComponentCodecJson.TryGetString(root, "mode", out var modeText)
                || !root.TryGetProperty("beneficiaries", out var entries)
                || entries.ValueKind != System.Text.Json.JsonValueKind.Array
                || entries.GetArrayLength() == 0)
                return Invalid("The inheritance plan needs a mode and beneficiaries.");

            var mode = modeText switch
            {
                nameof(InheritanceDistributionMode.Equal) =>
                    InheritanceDistributionMode.Equal,
                nameof(InheritanceDistributionMode.Weighted) =>
                    InheritanceDistributionMode.Weighted,
                _ => (InheritanceDistributionMode?)null,
            };
            if (mode is not { } validMode)
                return Invalid("The inheritance plan has an invalid mode.");

            var beneficiaries = ImmutableArray.CreateBuilder<InheritanceBeneficiary>(
                entries.GetArrayLength());
            var seen = new HashSet<Guid>(entries.GetArrayLength());
            foreach (var entry in entries.EnumerateArray())
            {
                if (!ComponentCodecJson.HasClosedProperties(entry, ["recipient", "weight"])
                    || !ComponentCodecJson.TryGetGuid(entry, "recipient", out var recipientGuid)
                    || !ComponentCodecJson.TryGetInt64(entry, "weight", out var weight)
                    || weight < 1
                    || !seen.Add(recipientGuid))
                    return Invalid("Every beneficiary needs a unique id and a positive weight.");

                beneficiaries.Add(new InheritanceBeneficiary(
                    new EntityId(recipientGuid), weight));
            }

            var plan = new InheritancePlan(beneficiaries.ToImmutable(), validMode);
            var validation = InheritancePlans.ValidateStructure(plan);
            return validation.IsFailure
                ? Invalid(validation.Error?.Message ?? "Invalid inheritance plan.")
                : Result<InheritancePlan>.Success(plan);
        }
    }

    private static Result<InheritancePlan> Invalid(string message)
        => Result<InheritancePlan>.Failure(new Error(
            "inheritance.plan_invalid", message, ErrorSeverity.Error));
}
