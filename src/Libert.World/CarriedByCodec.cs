using System.Text.Json;
using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Serialization contract of <see cref="CarriedBy"/> under the stable key
/// "world.carried_by". A present component means carried; an absent component
/// means on the ground, including in legacy captures written before this codec.
/// </summary>
public sealed class CarriedByCodec : IComponentCodec<CarriedBy>
{
    public ContentId Key { get; } = ContentId.Parse("world.carried_by");

    public string Write(CarriedBy component)
    {
        if (component.Carrier.IsEmpty)
            throw new InvalidOperationException(
                "A carried object needs a non-empty carrier id.");

        return new JsonObject
        {
            ["carrier"] = component.Carrier.Value.ToString("D")
        }.ToJsonString();
    }

    public Result<CarriedBy> Read(string json)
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
            || obj["carrier"] is not JsonValue carrierValue
            || !carrierValue.TryGetValue<string>(out var carrierText)
            || !Guid.TryParse(carrierText, out var carrierGuid)
            || carrierGuid == Guid.Empty)
            return Invalid("A carried object needs a valid carrier id.");

        return Result<CarriedBy>.Success(
            new CarriedBy(new EntityId(carrierGuid)));
    }

    private static Result<CarriedBy> Invalid(string message)
        => Result<CarriedBy>.Failure(new Error(
            "world.carried_by_invalid", message, ErrorSeverity.Error));
}
