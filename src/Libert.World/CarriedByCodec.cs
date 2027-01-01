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

        // A GUID is safe JSON text without escaping; avoid allocating a DOM
        // node for this frequently restored component.
        var carrier = component.Carrier.Value.ToString("D");
        return $"{{\"carrier\":\"{carrier}\"}}";
    }

    public Result<CarriedBy> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The carried-by value is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["carrier"])
                || !ComponentCodecJson.TryGetGuid(root, "carrier", out var carrierGuid))
                return Invalid("A carried object needs a valid carrier id.");

            return Result<CarriedBy>.Success(
                new CarriedBy(new EntityId(carrierGuid)));
        }
    }

    private static Result<CarriedBy> Invalid(string message)
        => Result<CarriedBy>.Failure(new Error(
            "world.carried_by_invalid", message, ErrorSeverity.Error));
}
