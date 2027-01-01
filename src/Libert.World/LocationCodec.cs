using System.Text.Json.Nodes;
using Libert.Core.Entities;
using Libert.Core.Identity;
using Libert.Core.Results;

namespace Libert.World;

/// <summary>
/// Serialization contract of <see cref="Location"/> under the stable key
/// "world.location". Every coordinate pair is valid, so the writer has
/// nothing to refuse; the reader only insists on two integers.
/// </summary>
public sealed class LocationCodec : IComponentCodec<Location>
{
    public ContentId Key { get; } = ContentId.Parse("world.location");

    public string Write(Location component)
        => new JsonObject
        {
            ["x"] = component.Position.X,
            ["y"] = component.Position.Y
        }.ToJsonString();

    public Result<Location> Read(string json)
    {
        if (!ComponentCodecJson.TryParse(json, out var document) || document is null)
            return Invalid("The location is not valid, unambiguous JSON.");

        using (document)
        {
            var root = document.RootElement;
            if (!ComponentCodecJson.HasClosedProperties(root, ["x", "y"])
                || !ComponentCodecJson.TryGetInt64(root, "x", out var x)
                || !ComponentCodecJson.TryGetInt64(root, "y", out var y))
                return Invalid("A location needs only two integer coordinates.");

            return Result<Location>.Success(new Location(new WorldPosition(x, y)));
        }
    }

    private static Result<Location> Invalid(string message)
        => Result<Location>.Failure(new Error(
            "world.location_invalid", message, ErrorSeverity.Error));
}
