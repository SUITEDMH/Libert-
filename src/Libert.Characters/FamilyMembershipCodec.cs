using System.Text.Json;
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
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }

        if (node is not JsonObject obj)
            return Invalid("The membership must be a JSON object.");
        if (obj["family"] is not JsonValue familyValue
            || !familyValue.TryGetValue<string>(out var familyText)
            || !Guid.TryParse(familyText, out var familyGuid)
            || familyGuid == Guid.Empty)
            return Invalid("A membership needs a valid family id.");
        if (obj["role"] is not JsonValue roleValue
            || !roleValue.TryGetValue<byte>(out var roleByte)
            || !Enum.IsDefined(typeof(FamilyRole), roleByte))
            return Invalid("A membership needs a defined family role.");

        return Result<FamilyMembership>.Success(
            new FamilyMembership(new EntityId(familyGuid),
                (FamilyRole)roleByte));
    }

    private static Result<FamilyMembership> Invalid(string message)
        => Result<FamilyMembership>.Failure(new Error(
            "family.membership_invalid", message, ErrorSeverity.Error));
}
