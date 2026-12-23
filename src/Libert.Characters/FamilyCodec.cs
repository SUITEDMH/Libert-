using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.Characters;

/// <summary>
/// Serialization contract of <see cref="Family"/> under the stable key
/// "family.name". The reader refuses anything but a non-empty name.
/// </summary>
public sealed class FamilyCodec : IComponentCodec<Family>
{
    public ContentId Key { get; } = ContentId.Parse("family.name");

    public string Write(Family component)
    {
        if (string.IsNullOrWhiteSpace(component.Name))
            throw new InvalidOperationException(
                "A family needs a non-empty name.");

        return new JsonObject { ["name"] = component.Name }.ToJsonString();
    }

    public Result<Family> Read(string json)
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
            || obj["name"] is not JsonValue nameValue
            || !nameValue.TryGetValue<string>(out var name)
            || string.IsNullOrWhiteSpace(name))
            return Invalid("A family needs a non-empty name.");

        // The Families service stores trimmed names; same rule on read.
        return Result<Family>.Success(new Family(name.Trim()));
    }

    private static Result<Family> Invalid(string message)
        => Result<Family>.Failure(new Error(
            "family.name_invalid", message, ErrorSeverity.Error));
}
