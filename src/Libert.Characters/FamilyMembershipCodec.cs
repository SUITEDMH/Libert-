using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="FamilyMembership"/> under the stable
/// key "character.family". The reader re-checks the rules: a valid family
/// id and a defined role.
/// </summary>
public sealed class FamilyMembershipCodec : IComponentCodec<FamilyMembership>
{
    public ContentId Key { get; } = ContentId.Parse("character.family");

    public string Write(FamilyMembership component)
    {
        if (component.Family.IsEmpty || !Enum.IsDefined(component.Role))
            throw new InvalidOperationException(
                $"The membership toward '{component.Family}' breaks the family rules.");

        return new JsonObject
        {
            ["family"] = component.Family.Value.ToString("D"),
            ["role"] = (byte)component.Role
        }.ToJsonString();
    }

    public Result<FamilyMembership> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The membership is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["family", "role"])
                || !ComponentCodecJson.TryGetGuid(root, "family", out var familyGuid)
                || !ComponentCodecJson.TryGetByte(root, "role", out var roleByte)
                || !Enum.IsDefined(typeof(FamilyRole), roleByte))
                return Invalid("A membership needs a valid family id and a defined role.");

            return Result<FamilyMembership>.Success(
                new FamilyMembership(new EntityId(familyGuid), (FamilyRole)roleByte));
        }
    }

    private static Result<FamilyMembership> Invalid(string message)
        => Result<FamilyMembership>.Failure(new Error(
            "family.membership_invalid", message, ErrorSeverity.Error));
}
